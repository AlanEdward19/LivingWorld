using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1433: dois carros andando não passam um por dentro do outro. Na partida, quem sai olha as idas já em curso, ponto a ponto da rota, e marca onde freia e quanto espera (<see cref="CarTrip.Waits"/>): atrás de
/// um carro mais lento, no cruzamento em que o outro chega antes ou diante de quem vem de frente. Se a espera passa de <c>WaitS</c>, procura outra rua; sem ela, sai mais tarde ou vai a pé. No caminho só resta olhar o
/// que ninguém previa (<see cref="Look"/>): o carro que um corpo dirige e o largado na rua. Ninguém fica parado para sempre: passada a espera, dá a volta e, sem por onde, deixa o carro ali e segue a pé.</summary>
internal static class CarTraffic
{
    private const double Pad = 0.15; // células a mais em volta da lataria, na conta da partida: ela olha ponto a ponto, e na curva o canto passa um pouco disso entre dois pontos
    private const double Brake = 6; // m/s²: o freio de um carro comum
    private const int LookSteps = 12; // até quantos pontos adiante quem dirige olha
    private const int LaterTimes = 10; // na vaga de casa se espera até tantas vezes o máximo da rua
    private const long PauseMs = 1000; // de quanto em quanto tempo quem parou olha de novo

    /// <summary>Os pontos da rota com o rumo da lataria em cada um, e o retângulo que os cobre.</summary>
    private sealed class Course(CarGround.Body body, List<(double X, double Y)> line, double axle)
    {
        public readonly CarGround.Body Body = body;
        public readonly (double X, double Y, double Cos, double Sin)[] At = [.. Enumerable.Range(0, line.Count).Select(i => CarGround.PoseOn(line, i, axle))];
        public readonly double Left = line.Min(p => p.X), Right = line.Max(p => p.X), Top = line.Min(p => p.Y), Bottom = line.Max(p => p.Y);
        public (double X, double Y, double Cos, double Sin) On(double along) => CarGround.PoseOn(line, along, axle);
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<CellCoord>, Course> Courses = new();

    /// <summary>Quanto se espera na rua, no máximo; nulo sem o bloco da batida no dado: o mundo de antes.</summary>
    private static long? MostMs(WorldState world) => CarCrash.RulesOf(world) is { WaitS: > 0 } rules ? (long)(rules.WaitS * 1000) : null;

    private static Course? CourseOf(WorldState world, Building home, CarTrip trip)
    {
        if (trip.Route.Count < 2 || CarGround.BodyOf(world, home) is not { } body) return null;
        var key = trip.Line ?? trip.Route;
        if (Courses.TryGetValue(key, out var known) && known.Body == body) return known;
        var course = new Course(body, [.. Enumerable.Range(0, trip.Route.Count).Select(trip.PointAt)], body.Axle * (trip.Line is null ? 1 : 2));
        Courses.AddOrUpdate(key, course);
        return course;
    }

    // ---------------- na partida ----------------

    /// <summary>A ida com as esperas dela, ou nula se uma passa do máximo. <paramref name="patient"/>: na vaga de casa se espera mais.</summary>
    internal static CarTrip? Fit(WorldState world, Building home, CarTrip trip, bool patient)
    {
        trip = trip with { Waits = null, WaitsBack = null };
        if (MostMs(world) is not { } most || Others(world, home, trip) is not { Count: > 0 } others || CourseOf(world, home, trip) is not { } mine) return trip;
        if (!trip.Fetch)
        {
            if (Solve(Busy(trip, mine, others, back: false), trip.CellMs, most, patient ? most * LaterTimes : most) is not { } go) return null;
            if (go.Count > 0) trip = trip with { Waits = go };
        }

        if (Solve(Busy(trip, mine, others, back: true), trip.CellMs, most, patient ? most * LaterTimes : most) is not { } come) return null;
        if (come.Count > 0) trip = trip with { WaitsBack = come };
        return trip.HomeMs - trip.LegMs(true) > trip.OutMs + (trip.Fetch ? 0 : trip.LegMs(false)) ? trip : null;
    }

    /// <summary>#1367: a viagem de hora marcada passa como está, sem encostar em nenhum carro em curso nem num largado fora de vaga?</summary>
    internal static bool Clear(WorldState world, Building home, CarTrip trip)
    {
        var parked = DailyCar.Parked(world, home);
        if (parked.Count > 0 && trip.Route.Any(parked.Contains)) return false;
        if (Others(world, home, trip) is not { Count: > 0 } others || CourseOf(world, home, trip) is not { } mine) return true;
        var clock = Clocks.GetValue(trip.Waits ?? (object)trip.Route, _ => new Clock(trip, mine)); // a viagem de hora marcada tem sempre as mesmas paradas
        foreach (var (other, course) in others)
        {
            if (!clock.Together(trip, other, course.At.Length - 1)) continue; // parado longe, no trabalho, enquanto esta passa
            double reach = mine.Body.Half + mine.Body.Side + course.Body.Half + course.Body.Side;
            for (int j = 0, last = course.At.Length - 1; j <= last; j++)
            {
                var at = course.At[j];
                if (at.X < mine.Left - reach || at.X > mine.Right + reach || at.Y < mine.Top - reach || at.Y > mine.Bottom + reach) continue;
                ((long From, long To) First, (long From, long To) Second)? there = null;
                foreach (int i in clock.Near(at.X, at.Y))
                {
                    var own = mine.At[i];
                    if (i == 0 || !trip.Off && i == mine.At.Length - 1 || Math.Abs(own.X - at.X) > reach || Math.Abs(own.Y - at.Y) > reach) continue;
                    var (first, second) = there ??= Spans(other, j, j == last);
                    if ((clock.Meets(trip, i, first) || clock.Meets(trip, i, second)) && CarGround.Touch(own, mine.Body, at, course.Body, Pad)) return false;
                }
            }
        }

        return true;
    }

    /// <summary>Quando a outra viagem está no ponto <paramref name="j"/> da rota dela, na ida e na volta (a mesma conta de <see cref="Busy"/>).</summary>
    private static ((long From, long To) First, (long From, long To) Second) Spans(CarTrip other, int j, bool last)
    {
        (long, long) never = (long.MaxValue, long.MinValue);
        long step = other.CellMs;
        if (last && !other.Off) return ((other.Fetch ? long.MinValue / 4 : other.OutMs + other.ArriveMs(j, false) - step, other.HomeMs - other.ArriveMs(j, true) + step), never);
        return (other.Fetch ? never : (other.OutMs + other.ArriveMs(j, false) - step, other.OutMs + other.LeaveMs(j, false) + step), (other.HomeMs - other.LeaveMs(j, true) - step, other.HomeMs - other.ArriveMs(j, true) + step));
    }

    /// <summary>A que horas a viagem chega a cada ponto e sai dele, contadas da saída na ida e da chegada na volta.</summary>
    private sealed class Clock(CarTrip trip, Course mine)
    {
        private readonly int _side = SideOf(mine);
        private readonly Dictionary<(int X, int Y), int[]> _near = Squares(mine, SideOf(mine));

        /// <summary>O lado, em células, de um quadrado do mapa: o dobro do maior alcance deste veículo com outro do tamanho dele. Quem está num só pode encostar no que passa nele ou nos vizinhos.</summary>
        private static int SideOf(Course mine) => Math.Max(16, (int)Math.Ceiling(4 * (mine.Body.Half + mine.Body.Side)));

        /// <summary>Os pontos do trajeto perto de (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public int[] Near(double x, double y) => _near.GetValueOrDefault(((int)Math.Floor(x / _side), (int)Math.Floor(y / _side)), []);

        private static Dictionary<(int X, int Y), int[]> Squares(Course mine, int side)
        {
            var near = new Dictionary<(int X, int Y), List<int>>();
            for (int i = 0; i < mine.At.Length; i++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var square = ((int)Math.Floor(mine.At[i].X / side) + dx, (int)Math.Floor(mine.At[i].Y / side) + dy);
                        if (!near.TryGetValue(square, out var list)) near[square] = list = [];
                        list.Add(i);
                    }
            return near.ToDictionary(s => s.Key, s => s.Value.ToArray());
        }

        private readonly (long In, long Out)[] _go = Of(trip, false), _back = Of(trip, true);

        private static (long In, long Out)[] Of(CarTrip trip, bool back) => [.. Enumerable.Range(0, trip.Route.Count).Select(i => (trip.ArriveMs(i, back), trip.LeaveMs(i, back)))];

        /// <summary>Alguma perna de <paramref name="other"/> acontece durante uma perna desta? Quem espera dentro do mapa (<c>Off</c> falso) conta o tempo todo.</summary>
        public bool Together(CarTrip trip, CarTrip other, int last)
        {
            if (!other.Off) return true;
            long step = other.CellMs;
            return !other.Fetch && Crosses(other.OutMs - step, other.OutMs + other.LeaveMs(last, false) + step) || Crosses(other.HomeMs - other.LeaveMs(last, true) - step, other.HomeMs + step);
            bool Crosses(long from, long to) => from <= trip.OutMs + _go[^1].Out && to >= trip.OutMs || from <= trip.HomeMs && to >= trip.HomeMs - _back[^1].Out;
        }

        public bool Meets(CarTrip trip, int i, (long From, long To) span) =>
            span.From <= trip.OutMs + _go[i].Out && span.To >= trip.OutMs + _go[i].In || span.From <= trip.HomeMs - _back[i].In && span.To >= trip.HomeMs - _back[i].Out;
    }

    private static readonly ConditionalWeakTable<object, Clock> Clocks = new();

    /// <summary>As células que os outros ocupam onde esta ida cruza com eles: a volta passa longe delas.</summary>
    internal static HashSet<CellCoord> Contested(WorldState world, Building home, CarTrip trip)
    {
        var cells = new HashSet<CellCoord>();
        if (CourseOf(world, home, trip) is not { } mine) return cells;
        foreach (var (_, course) in Others(world, home, trip))
            foreach (var at in course.At)
                if (mine.At.Any(own => CarGround.Touch(own, mine.Body, at, course.Body, Pad))) Around(cells, at, course.Body, mine.Body);
        return cells;
    }

    private static void Around(HashSet<CellCoord> cells, (double X, double Y, double Cos, double Sin) at, CarGround.Body body, CarGround.Body mine)
    {
        int reach = (int)Math.Ceiling(body.Half + mine.Side);
        var (cx, cy) = ((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
        for (int y = cy - reach; y <= cy + reach; y++)
            for (int x = cx - reach; x <= cx + reach; x++)
                if (CarGround.Touch((x + 0.5, y + 0.5, at.Cos, at.Sin), mine, at, body)) cells.Add(new CellCoord(x, y));
    }

    /// <summary>As outras idas da cidade em curso no mesmo tempo e no mesmo pedaço dela.</summary>
    private static List<(CarTrip Trip, Course Course)> Others(WorldState world, Building home, CarTrip trip)
    {
        var others = new List<(CarTrip, Course)>();
        Course? mine = null;
        foreach (var (other, going) in DailyCar.Going(world))
        {
            if (other.Id == home.Id || other.City != home.City || going.HomeMs < trip.OutMs || going.OutMs > trip.HomeMs) continue;
            mine ??= CourseOf(world, home, trip);
            if (mine is null) return others;
            if (CourseOf(world, other, going) is not { } course) continue;
            double reach = mine.Body.Half + course.Body.Half + 1;
            if (course.Left <= mine.Right + reach && course.Right >= mine.Left - reach && course.Top <= mine.Bottom + reach && course.Bottom >= mine.Top - reach) others.Add((going, course));
        }

        return others;
    }

    /// <summary>De cada ponto da rota, quando algum outro carro o ocupa, contado do começo da perna (na volta, da chegada para trás). As pontas em vaga ficam livres: ninguém passa por elas.</summary>
    private static List<(long From, long To)>?[] Busy(CarTrip trip, Course mine, List<(CarTrip Trip, Course Course)> others, bool back)
    {
        int count = mine.At.Length;
        var busy = new List<(long From, long To)>?[count];
        foreach (var (other, course) in others)
        {
            int last = course.At.Length - 1;
            double reach = mine.Body.Half + mine.Body.Side + course.Body.Half + course.Body.Side;
            for (int j = 0; j <= last; j++)
            {
                var at = course.At[j];
                if (at.X < mine.Left - reach || at.X > mine.Right + reach || at.Y < mine.Top - reach || at.Y > mine.Bottom + reach) continue;
                (long From, long To)? stay = null, go = null, come = null;
                for (int i = 1; i < count - (trip.Off ? 0 : 1); i++)
                {
                    var own = mine.At[i];
                    if (Math.Abs(own.X - at.X) > reach || Math.Abs(own.Y - at.Y) > reach || !CarGround.Touch(own, mine.Body, at, course.Body, Pad)) continue;
                    if (stay is null && go is null && come is null)
                    {
                        long step = other.CellMs;
                        if (j == last && !other.Off) stay = (other.Fetch ? long.MinValue / 4 : other.OutMs + other.ArriveMs(j, false) - step, other.HomeMs - other.ArriveMs(j, true) + step);
                        else
                        {
                            if (!other.Fetch) go = (other.OutMs + other.ArriveMs(j, false) - step, other.OutMs + other.LeaveMs(j, false) + step);
                            come = (other.HomeMs - other.LeaveMs(j, true) - step, other.HomeMs - other.ArriveMs(j, true) + step);
                        }
                    }

                    foreach (var span in new[] { stay, go, come })
                        if (span is var (from, to)) (busy[i] ??= []).Add(back ? (trip.HomeMs - to, trip.HomeMs - from) : (from - trip.OutMs, to - trip.OutMs));
                }
            }
        }

        return busy;
    }

    /// <summary>As esperas com que a perna acaba mais cedo sem estar num ponto na hora de outro: de cada intervalo livre de um ponto passa-se aos do ponto seguinte, esperando no de trás. Nulas se não há.</summary>
    private static List<CarWait>? Solve(List<(long From, long To)>?[] busy, long step, long most, long atHome)
    {
        var layers = new List<(long At, long Until, int By)>[busy.Length];
        layers[0] = [(0, long.MaxValue / 4, -1)];
        for (int i = 1; i < busy.Length; i++)
        {
            layers[i] = [];
            long free = long.MinValue / 4;
            if (busy[i] is { } spans)
            {
                spans.Sort();
                foreach (var (from, to) in spans)
                {
                    if (from - step >= free) Reach(i, free, from - step);
                    free = Math.Max(free, to + step);
                }
            }

            Reach(i, free, long.MaxValue / 4);
            if (layers[i].Count == 0) return null;
        }

        var waits = new List<CarWait>();
        for (int i = busy.Length - 1, at = 0; i > 0; i--) // o primeiro intervalo é o que chega antes
        {
            var (now, _, by) = layers[i][at];
            long wait = now - step - layers[i - 1][by].At;
            if (wait > 0) waits.Add(new CarWait(i - 1, wait));
            at = by;
        }

        waits.Reverse();
        return waits;

        void Reach(int i, long free, long until)
        {
            (long At, long Until, int By)? best = null;
            for (int k = 0; k < layers[i - 1].Count; k++)
            {
                var (at, stays, _) = layers[i - 1][k];
                long arrive = Math.Max(at + step, free);
                if (arrive <= until && arrive - step <= stays && arrive - step - at <= (i == 1 ? atHome : most) && (best is null || arrive < best.Value.At)) best = (arrive, until, k);
            }

            if (best is { } found) layers[i].Add(found);
        }
    }

    // ---------------- no caminho ----------------

    private readonly record struct Car(Building Home, CarGround.Body Body, (double X, double Y, double Cos, double Sin) At, Npc? Driver);

    /// <summary>Chegando ao ponto <paramref name="at"/>, quem dirige olha à frente. Devolve a ida mudada (parou mais um pouco, ou deu a volta), nula se pode seguir. <paramref name="stuck"/>: esperou o máximo e não há por onde.</summary>
    internal static CarTrip? Look(WorldState world, TickContext ctx, Building home, CarTrip trip, Npc driver, int at, bool back, long nowMs, out bool stuck)
    {
        stuck = false;
        if (MostMs(world) is not { } most || world.TickDeltaMs > PauseMs || CourseOf(world, home, trip) is not { } mine) return null; // com o tempo acelerado o carro salta trechos inteiros, e só vale a conta da partida
        int way = back ? -1 : 1, last = trip.Route.Count - 1;
        double stepM = Math.Max(0.1, world.Players.CellM) * (trip.Line is null ? 1 : 0.5), mps = stepM * 1000 / trip.CellMs, stopM = mps * mps / (2 * Brake);
        int ahead = Math.Min(LookSteps, (int)Math.Ceiling(stopM / stepM) + 2);
        var still = Still(world, home);
        for (int k = 1; k <= ahead && at + k * way is var i && i > 0 && i <= last; k++)
        {
            if (i == last && !trip.Off) break; // a vaga em que ele para
            Car? hit = null;
            foreach (var car in still)
                if (CarGround.Touch(mine.At[i], mine.Body, car.At, car.Body)) { hit = car; break; }
            if (hit is null && k <= 2) hit = Moving(world, home, mine, i, back ? trip.HomeMs - trip.LeaveMs(i, true) : trip.OutMs + trip.ArriveMs(i, false));
            if (hit is not { } other) continue;
            long waited = trip.LeaveMs(at, back) - trip.ArriveMs(at, back);
            if (waited == 0 && other.Driver is { ControllerId: not null } && k * stepM < stopM) // apareceu na frente sem dar tempo de frear
            {
                CarCrash.Into(world, ctx, home, driver, other.Home, trip.Route[Math.Clamp(at - way, 0, last)], trip.Route[at], mps);
                if (home.Edit?.Trip is not { Lost: false } after || after.OutMs != trip.OutMs) return null;
                trip = after;
            }

            if (waited < most) return Wait(trip, at, back, PauseMs);
            var round = Round(world, home, trip, driver, other, at, back, nowMs);
            stuck = round is null;
            return round;
        }

        return null;
    }

    private static CarTrip Wait(CarTrip trip, int at, bool back, long ms)
    {
        var waits = ((back ? trip.WaitsBack : trip.Waits) ?? []).ToList();
        int known = waits.FindIndex(w => w.At >= at);
        if (known >= 0 && waits[known].At == at) waits[known] = new CarWait(at, waits[known].Ms + ms);
        else waits.Insert(known < 0 ? waits.Count : known, new CarWait(at, ms));
        return back ? trip with { WaitsBack = waits, HomeMs = trip.HomeMs + ms } : trip with { Waits = waits };
    }

    /// <summary>Do ponto em que parou, outro caminho até o fim da perna, longe do que está na frente.</summary>
    private static CarTrip? Round(WorldState world, Building home, CarTrip trip, Npc driver, Car other, int at, bool back, long nowMs)
    {
        int from = back ? at + 1 : at - 1;
        if (trip.Line is not { } line || from < 0 || from >= line.Count || CarGround.BodyOf(world, home) is not { } body) return null;
        var blocked = DailyCar.Parked(world, home);
        Around(blocked, other.At, other.Body, body);
        var heading = (line[at], line[at].X - line[from].X, line[at].Y - line[from].Y);
        var goal = trip.Route[back ? 0 : ^1];
        if (DailyCar.Resume(world, driver, home, heading, trip.Route[at], goal, !back && trip.Off, blocked) is not { Count: > 1 } fresh) return null;
        var whole = back ? [.. fresh.AsEnumerable().Reverse(), .. line.Skip(at + 1)] : line.Take(at).Concat(fresh).ToList();
        var next = trip with { Line = whole, Route = [.. whole.Select(p => CarRoad.CellOf(world, p.X, p.Y))], WaitsBack = null, Waits = back || trip.Waits is null ? null : [.. trip.Waits.Where(w => w.At <= at)] };
        if (back) next = next with { HomeMs = nowMs + (fresh.Count - 1) * trip.CellMs };
        long leg = next.LegMs(false);
        if (back) return next.Fetch ? next : next with { OutMs = Math.Min(trip.OutMs, nowMs - leg - 1) }; // a ida já passou, com qualquer comprimento
        return next.HomeMs - next.LegMs(true) > next.OutMs + leg ? next : null;
    }

    /// <summary>O que ninguém previa na partida: os carros que um corpo dirige agora e os largados na rua.</summary>
    private static List<Car> Still(WorldState world, Building home)
    {
        var cars = new List<Car>();
        foreach (var (driver, own) in Driven(world))
            if (own.Id != home.Id && own.City == home.City && CarGround.BodyOf(world, own) is { } body) cars.Add(new Car(own, driver.Fine is null ? body with { Side = body.Half } : body, PoseOf(world, driver), driver)); // de quem anda de célula em célula não se sabe o rumo
        if (CarBays.Of(world) is { } lot)
            foreach (var (own, at, axis) in CarWalk.StraysOf(world, lot).Cars)
                if (own.Id != home.Id && own.City == home.City && CarGround.BodyOf(world, own) is { } body) cars.Add(new Car(own, body, (at.X + 0.5, at.Y + 0.5, axis.X, axis.Y), null));
        return cars;
    }

    private static List<(Npc Driver, Building Home)> Driven(WorldState world)
    {
        if (world.CarsDriven is var (tick, cars) && tick == world.CurrentDate.TotalMilliseconds) return cars;
        cars = [];
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.BodyTask is { Action: HomeFreight.DriveAction } task && world.FindBuilding(new BuildingId(task.Building)) is { } home) cars.Add((npc, home));
        world.CarsDriven = (world.CurrentDate.TotalMilliseconds, cars);
        return cars;
    }

    private static (double X, double Y, double Cos, double Sin) PoseOf(WorldState world, Npc driver)
    {
        if (driver.Fine is not { } fine) return (driver.CurrentLocation.X + 0.5, driver.CurrentLocation.Y + 0.5, 1, 0);
        double far = Math.Sqrt((double)fine.HeadingX * fine.HeadingX + (double)fine.HeadingY * fine.HeadingY);
        return (fine.X / (double)FinePose.PerCell, fine.Y / (double)FinePose.PerCell, far > 0 ? fine.HeadingX / far : 1, far > 0 ? fine.HeadingY / far : 0);
    }

    /// <summary>A outra ida que estará neste ponto da rota nesta hora: só acontece depois de uma mudança no meio do caminho.</summary>
    private static Car? Moving(WorldState world, Building home, Course mine, int i, long whenMs)
    {
        Car? hit = null;
        foreach (var (other, trip) in DailyCar.Going(world)) // o de menor id: a ordem do índice não é a mesma depois de abrir um save
            if (other.Id != home.Id && other.City == home.City && (hit is null || other.Id.Value < hit.Value.Home.Id.Value) && PoseAt(world, other, trip, whenMs) is var (pose, body) && CarGround.Touch(mine.At[i], mine.Body, pose, body)) hit = new Car(other, body, pose, null);
        return hit;
    }

    /// <summary>O meio, o rumo e o tamanho do carro desta ida numa hora qualquer dela; nulos na vaga de casa ou fora do mapa.</summary>
    internal static ((double X, double Y, double Cos, double Sin) At, CarGround.Body Body)? PoseAt(WorldState world, Building home, CarTrip trip, long whenMs)
    {
        if (!trip.Fetch && whenMs < trip.OutMs || whenMs >= trip.HomeMs || CourseOf(world, home, trip) is not { } course) return null;
        bool going = !trip.Fetch && whenMs < trip.OutMs + trip.LegMs(false), coming = whenMs >= trip.HomeMs - trip.LegMs(true);
        if (!going && !coming && trip.Off) return null;
        return (course.On(going ? trip.Along(whenMs - trip.OutMs, false) : coming ? trip.Along(trip.HomeMs - whenMs, true) : trip.Route.Count - 1), course.Body);
    }

    /// <summary>Quem leva o carro numa busca de móvel (<see cref="HomeHaulTrip"/>) tem ao lado um carro andando: espera ele passar. O que parou por causa dele não o segura.</summary>
    internal static bool Yields(WorldState world, Npc driver, Building home, long nowMs)
    {
        if (MostMs(world) is null || world.TickDeltaMs > PauseMs || CarGround.BodyOf(world, home) is not { } body) return false;
        var at = PoseOf(world, driver);
        foreach (var (other, trip) in DailyCar.Going(world))
            if (other.Id != home.Id && other.City == home.City && PoseAt(world, other, trip, nowMs) is var (pose, size) && PoseAt(world, other, trip, nowMs + PauseMs / 2)?.At != pose && !CarGround.Touch(at, body, pose, size) && CarGround.Touch(at, body, pose, size, 1.5)) return true;
        return false;
    }
}
