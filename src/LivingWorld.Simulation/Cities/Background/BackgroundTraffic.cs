using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Cities.Background;

/// <summary>#257: um carro de passagem: entra por uma ponta da cidade e sai por outra, sem parar. <c>Line</c>: os pontos em meias células, um a cada <c>CellMs</c>.</summary>
public sealed record BackgroundCar(long Id, long OutMs, long CellMs, IReadOnlyList<CellCoord> Route, IReadOnlyList<CellCoord> Line, HomeVehicle Model, string Color)
{
    public long ArriveMs => OutMs + (Line.Count - 1) * CellMs;
}

/// <summary>#257 (ADR-0095): o trânsito de passagem. As cidades têm poucos itinerários (de ponta a ponta, cada um na sua mão) e, entre cada dois, a conta feita uma vez de com que diferença de saída dois
/// carros se encostariam. A hora de saída de cada carro foge dessas diferenças: nenhum passa por dentro de outro, e ninguém precisa ser movido a cada tick. Os carros das casas olham estes ao sair
/// (<see cref="CarTraffic"/>).</summary>
public static class BackgroundTraffic
{
    private const long Minute = 60_000, Hour = 60 * Minute, Day = 24 * Hour;
    private const int Gates = 8, MaxOpen = 200_000;
    private const double Mps = 8; // 29 km/h: rua de cidade
    private const double Pad = 0.25; // células de folga em volta da lataria
    private const int Headway = 24; // meias células entre dois carros na mesma faixa (18 m)
    private static readonly int[] PerMille = [60, 30, 20, 20, 50, 200, 500, 900, 1000, 850, 750, 750, 850, 800, 750, 800, 900, 1000, 1000, 800, 600, 450, 300, 150];
    private static readonly (int X, int Y)[] Ways = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];

    private sealed record Way(CellCoord[] Line, CellCoord[] Route, (double X, double Y, double Cos, double Sin)[] Poses);

    private sealed class Net
    {
        public object? Lot;
        public long Stamp;
        public Way[] Ways = [];
        public HomeVehicle[] Models = [];
        public List<(int From, int To)>[,] Apart = new List<(int, int)>[0, 0]; // [a, b]: as saídas de b depois de a (em passos) em que os dois se encostam
        public readonly Dictionary<long, (int OutMs, int Way)[]> Days = [];
    }

    private static readonly ConditionalWeakTable<BackgroundPeople, Net> Nets = new();

    private static long CellMs(WorldState world) => Math.Max(1, (long)(Math.Max(0.1, world.Players.CellM) * 0.5 / Mps * 1000));

    private static Net? NetOf(WorldState world, City city)
    {
        if (!world.StreetsOn || HomeFreight.HaulOf(world) is not { } haul || CarBays.Of(world) is not { } lot) return null;
        if (Nets.TryGetValue(city.Background!, out var known) && known.Stamp == world.BuildingsStamp && ReferenceEquals(known.Lot, lot)) return known;
        var models = haul.Vehicles.Where(v => v.SizeM is { Count: >= 2 } s && s[0] is > 3 and < 5.3 && v.Open != true && v.TradeOnly != true).ToArray();
        var net = new Net { Lot = lot, Stamp = world.BuildingsStamp, Models = models };
        if (models.Length > 0)
        {
            var bodies = models.Select(v => CarGround.Body.Of(world, v)!.Value).ToArray();
            var body = new CarGround.Body(bodies.Max(b => b.Half), bodies.Max(b => b.Side), bodies.Max(b => b.Axle)); // o maior deles: o que cabe para ele cabe para todos
            lock (lot) net.Ways = Find(CityStreets.Of(world, city), lot.FitOf(body).Ground, city.Location, body);
            net.Apart = new List<(int, int)>[net.Ways.Length, net.Ways.Length];
            for (int a = 0; a < net.Ways.Length; a++)
                for (int b = 0; b < net.Ways.Length; b++) net.Apart[a, b] = Clashes(net.Ways[a], net.Ways[b], body, a == b);
        }
        Nets.AddOrUpdate(city.Background!, net);
        return net;
    }

    // ---------------- os itinerários ----------------

    private static Way[] Find(StreetNetwork streets, CarGround ground, CellCoord centre, CarGround.Body body)
    {
        var gates = new (CellCoord Cell, long Far)?[Gates];
        foreach (var cell in streets.Cells)
        {
            int dx = cell.X - centre.X, dy = cell.Y - centre.Y;
            int octant = Math.Abs(dx) > 2 * Math.Abs(dy) ? dx > 0 ? 0 : 4 : Math.Abs(dy) > 2 * Math.Abs(dx) ? dy > 0 ? 2 : 6 : dx > 0 ? dy > 0 ? 1 : 7 : dy > 0 ? 3 : 5;
            long far = (long)dx * dx + (long)dy * dy;
            if (gates[octant] is not { } best || far > best.Far || far == best.Far && (cell.Y, cell.X).CompareTo((best.Cell.Y, best.Cell.X)) < 0) gates[octant] = (cell, far);
        }
        var ways = new List<Way>();
        for (int a = 0; a < Gates; a++)
            foreach (int turn in new[] { 4, 3 })
            {
                int b = (a + turn) % Gates;
                if (gates[a] is not { } from || gates[b] is not { } to || from.Far < 400 || to.Far < 400) continue;
                // pelo centro: é lá que as ruas se enchem
                if (Path(streets, ground, body, from.Cell, centre, to.Cell) is not { } line) continue;
                var points = line.Select(p => (p.X / 2.0, p.Y / 2.0)).ToList();
                ways.Add(new Way([.. line], [.. line.Select(p => new CellCoord(p.X / 2, p.Y / 2))], [.. Enumerable.Range(0, line.Count).Select(i => CarGround.PoseOn(points, i, body.Axle * 2))]));
            }
        return [.. ways];
    }

    /// <summary>De <paramref name="from"/> a <paramref name="to"/> passando perto de <paramref name="via"/>: sempre à direita da rua, com curva aberta.</summary>
    private static List<CellCoord>? Path(StreetNetwork streets, CarGround ground, CarGround.Body body, CellCoord from, CellCoord via, CellCoord to)
    {
        static CellCoord Half(CellCoord c) => new(c.X * 2 + 1, c.Y * 2 + 1);
        if (Leg(streets, ground, body, Half(from), -1, Half(via), 40) is { } first && Leg(streets, ground, body, first.Line[^1], first.Way, Half(to), 8) is { } rest) return [.. first.Line, .. rest.Line.Skip(1)];
        return Leg(streets, ground, body, Half(from), -1, Half(to), 8)?.Line;
    }

    private static readonly ConditionalWeakTable<StreetNetwork, Dictionary<CellCoord, Dictionary<CellCoord, int>>> Fields = new();

    /// <summary>A quantas células de <paramref name="goal"/>, pela rua, cada célula de rua está.</summary>
    private static Dictionary<CellCoord, int> FieldOf(StreetNetwork streets, CellCoord goal)
    {
        var all = Fields.GetOrCreateValue(streets);
        if (all.TryGetValue(goal, out var known)) return known;
        var field = new Dictionary<CellCoord, int>();
        var queue = new Queue<CellCoord>();
        for (int reach = 0; reach < 24 && queue.Count == 0; reach++) // o meio da cidade pode cair numa quadra: vale a rua mais perto
            for (int y = -reach; y <= reach; y++)
                for (int x = -reach; x <= reach; x++)
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == reach && new CellCoord(goal.X + x, goal.Y + y) is var start && streets.Contains(start) && field.TryAdd(start, 0)) queue.Enqueue(start);
        while (queue.TryDequeue(out var at))
            foreach (var (x, y) in Ways)
                if (new CellCoord(at.X + x, at.Y + y) is var next && streets.Contains(next) && field.TryAdd(next, field[at] + 1)) queue.Enqueue(next);
        return all[goal] = field;
    }

    private static (List<CellCoord> Line, int Way)? Leg(StreetNetwork streets, CarGround ground, CarGround.Body body, CellCoord from, int facing, CellCoord goal, int near)
    {
        var far = FieldOf(streets, new(goal.X / 2, goal.Y / 2));
        var cost = new Dictionary<(int X, int Y, int Way), int>();
        var by = new Dictionary<(int X, int Y, int Way), (int X, int Y, int Way)>();
        var sides = new Dictionary<(int X, int Y, int Way), int>();
        var open = new PriorityQueue<(int X, int Y, int Way), (int, int)>();
        int entered = 0;
        if (facing >= 0) Push((from.X, from.Y, facing), 0, null);
        else
            for (int x = -6; x <= 6; x++) for (int y = -6; y <= 6; y++) for (int way = 0; way < 8; way++) // a faixa certa pode ser a do outro lado da ponta
                if (Side((from.X + x, from.Y + y, way)) >= 0) Push((from.X + x, from.Y + y, way), 4 * (Math.Abs(x) + Math.Abs(y)), null);
        while (open.TryDequeue(out var at, out var rank))
        {
            int spent = cost[at];
            if (rank.Item1 != spent + Left(at.X, at.Y)) continue;
            if (Math.Max(Math.Abs(at.X - goal.X), Math.Abs(at.Y - goal.Y)) <= near)
            {
                var line = new List<CellCoord>();
                for (var step = at; ; step = by[step]) { line.Add(new(step.X, step.Y)); if (!by.ContainsKey(step)) break; }
                line.Reverse();
                return (line, at.Way);
            }
            if (cost.Count > MaxOpen) return null;
            for (int turn = -1; turn <= 1; turn++)
            {
                int way = (at.Way + turn + 8) % 8;
                var next = (X: at.X + Ways[way].X, Y: at.Y + Ways[way].Y, Way: way);
                int side = Side(next);
                if (side < 0) continue;
                Push(next, spent + (Ways[way].X != 0 && Ways[way].Y != 0 ? 7 : 5) * (1 + side) + (turn == 0 ? 0 : 9), at);
            }
        }
        return null;

        void Push((int X, int Y, int Way) at, int spent, (int X, int Y, int Way)? back)
        {
            if (cost.TryGetValue(at, out int known) && known <= spent) return;
            cost[at] = spent;
            if (back is { } from) by[at] = from; else by.Remove(at);
            open.Enqueue(at, (spent + Left(at.X, at.Y), entered++));
        }

        // quanto falta pela rua, um pouco a mais do que custa: a busca segue em frente em vez de olhar a cidade inteira
        int Left(int x, int y) => far.TryGetValue(new(x / 2, y / 2), out int cells) ? cells * 13 : 1 << 20;

        // -1: não cabe; 0: na mão dele; mais: na contramão (a faixa do meio, ou a do outro lado)
        int Side((int X, int Y, int Way) at)
        {
            if (sides.TryGetValue(at, out int known)) return known;
            return sides[at] = Measure(at);
        }

        int Measure((int X, int Y, int Way) at)
        {
            double unit = Ways[at.Way].X != 0 && Ways[at.Way].Y != 0 ? Math.Sqrt(0.5) : 1, cos = Ways[at.Way].X * unit, sin = Ways[at.Way].Y * unit, x = at.X / 2.0, y = at.Y / 2.0;
            double right = Room(-sin, cos), left = Room(sin, -cos); // y cresce para baixo: a direita de quem vai para leste é o sul
            if (right < body.Side || left < body.Side || !ground.Clear(x, y, cos, sin) || ground.Bay(x, y, cos, sin) != -1) return -1;
            double wide = right + left;
            return wide < 4 * body.Side + 0.4 ? 1 : right > wide / 2 - body.Side - 0.05 ? 5 : 0;

            double Room(double ox, double oy)
            {
                double room = 0;
                while (room < 8 && streets.Contains(new CellCoord((int)Math.Floor(x + ox * (room + 0.13)), (int)Math.Floor(y + oy * (room + 0.13))))) room += 0.25;
                return room;
            }
        }
    }

    /// <summary>Com que atraso de <paramref name="b"/> sobre <paramref name="a"/> (em passos) os dois se encostam em algum ponto.</summary>
    private static List<(int From, int To)> Clashes(Way a, Way b, CarGround.Body body, bool same)
    {
        const int Block = 8;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int j = 0; j < b.Poses.Length; j++)
        {
            var key = ((int)b.Poses[j].X / Block, (int)b.Poses[j].Y / Block);
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = [];
            list.Add(j);
        }
        var hits = new SortedSet<int>();
        for (int i = 0; i < a.Poses.Length; i++)
        {
            int gx = (int)a.Poses[i].X / Block, gy = (int)a.Poses[i].Y / Block;
            for (int k = 0; k < 9; k++)
                if (grid.TryGetValue((gx + k % 3 - 1, gy + k / 3 - 1), out var list))
                    foreach (int j in list)
                        if (!hits.Contains(i - j) && CarGround.Touch(a.Poses[i], body, b.Poses[j], body, Pad)) hits.Add(i - j);
        }
        if (same) for (int d = -Headway; d <= Headway; d++) hits.Add(d);
        var spans = new List<(int From, int To)>();
        foreach (int hit in hits)
            if (spans.Count > 0 && hit <= spans[^1].To + 2) spans[^1] = (spans[^1].From, hit + 1);
            else spans.Add((hit - 1, hit + 1)); // um passo para cada lado: entre dois pontos também se anda
        return spans;
    }

    // ---------------- as saídas do dia ----------------

    private static (int OutMs, int Way)[] DayOf(WorldState world, City city, Net net, long day)
    {
        if (net.Days.TryGetValue(day, out var known)) return known;
        long step = CellMs(world);
        int longest = net.Ways.Max(w => w.Line.Length);
        ulong draw = world.Rng.StreamStateFor("background-traffic", unchecked(city.Background!.FirstId * 1_000_003L + day));
        var wanted = new List<(long OutMs, int Way)>();
        for (int hour = 0; hour < 24; hour++)
        {
            int cars = city.Background.CarsPerHour * PerMille[hour] / 1000;
            for (int i = 0; i < cars; i++)
            {
                long at = hour * Hour + (long)((i + WorldRng.NextDouble(ref draw)) * Hour / cars);
                wanted.Add((at, (int)(WorldRng.NextDouble(ref draw) * net.Ways.Length)));
            }
        }
        var gone = new List<(long OutMs, int Way)>(wanted.Count);
        long last = Day - longest * step; // à meia-noite a rua está vazia: cada dia é uma conta só dele
        foreach (var (want, way) in wanted)
        {
            long at = want;
            bool fits = false;
            for (int tries = 0; tries < 12 && !fits && at < last; tries++)
            {
                fits = true;
                for (int k = gone.Count - 1; k >= 0 && fits; k--)
                {
                    if (gone[k].OutMs < at - 2L * longest * step - Minute * 2) break; // as saídas ficam quase em ordem: daí para trás ninguém mais está na rua
                    foreach (var (from, to) in net.Apart[gone[k].Way, way])
                        if (at > gone[k].OutMs + from * step && at < gone[k].OutMs + to * step) { at = gone[k].OutMs + to * step; fits = false; break; }
                }
                if (at > want + Minute) break;
            }
            if (fits && at < last && at <= want + Minute) gone.Add((at, way));
        }
        foreach (long old in net.Days.Keys.Where(d => Math.Abs(d - day) > 1).ToList()) net.Days.Remove(old);
        return net.Days[day] = [.. gone.OrderBy(g => g.OutMs).ThenBy(g => g.Way).Select(g => ((int)g.OutMs, g.Way))];
    }

    /// <summary>Os carros de passagem que estão na rua em algum instante de <paramref name="fromMs"/> a <paramref name="toMs"/>.</summary>
    public static IReadOnlyList<BackgroundCar> Between(WorldState world, City city, long fromMs, long toMs)
    {
        if (city.Background is not { CarsPerHour: > 0 }) return [];
        var cars = new List<BackgroundCar>();
        lock (Nets)
        {
            if (NetOf(world, city) is not { Ways.Length: > 0 } net) return [];
            long step = CellMs(world);
            for (long day = Math.Max(0, fromMs / Day); day <= toMs / Day; day++)
            {
                var all = DayOf(world, city, net, day);
                long start = day * Day, oldest = fromMs - start - net.Ways.Max(w => w.Line.Length) * step;
                int low = 0, high = all.Length;
                while (low < high) { int mid = (low + high) / 2; if (all[mid].OutMs < oldest) low = mid + 1; else high = mid; }
                for (; low < all.Length && start + all[low].OutMs <= toMs; low++)
                {
                    var way = net.Ways[all[low].Way];
                    if (start + all[low].OutMs + (way.Line.Length - 1) * step < fromMs) continue;
                    ulong look = world.Rng.StreamStateFor("background-car", unchecked(city.Background.FirstId * 1_000_003L + start + all[low].OutMs * 31L + all[low].Way));
                    var model = net.Models[(int)(WorldRng.NextDouble(ref look) * net.Models.Length)];
                    string color = model.Colors is { Count: > 0 } colors ? colors[(int)(WorldRng.NextDouble(ref look) * colors.Count)] : model.Color;
                    cars.Add(new BackgroundCar(-(city.Background.FirstId * 1_000_000L + day % 10 * 100_000 + low + 1), start + all[low].OutMs, step, way.Route, way.Line, model, color));
                }
            }
        }
        return cars;
    }

    /// <summary>Para a medida: quantos itinerários, o tamanho deles e quantos carros saem por dia.</summary>
    internal static string Describe(WorldState world, City city)
    {
        lock (Nets)
            return NetOf(world, city) is not { Ways.Length: > 0 } net ? "sem itinerário"
                : $"{net.Ways.Length} itinerários de {net.Ways.Min(w => w.Line.Length)} a {net.Ways.Max(w => w.Line.Length)} passos; {DayOf(world, city, net, 1).Length} carros no dia";
    }

    /// <summary>Os mesmos, como idas: é assim que o carro de uma casa os vê ao escolher quando sair (<see cref="CarTraffic"/>).</summary>
    internal static IEnumerable<(CarTrip Trip, CarGround.Body Body)> TripsBetween(WorldState world, City city, long fromMs, long toMs)
    {
        foreach (var car in Between(world, city, fromMs, toMs))
            if (CarGround.Body.Of(world, car.Model) is { } body)
                yield return (new CarTrip(-1, car.OutMs, car.ArriveMs + Day, car.CellMs, 0, 0, car.Route, true) { Line = car.Line }, body);
    }
}
