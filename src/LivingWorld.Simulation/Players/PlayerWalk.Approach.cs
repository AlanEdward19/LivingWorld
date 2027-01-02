using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

public static partial class PlayerWalk
{
    /// <summary>Resultado de <see cref="Approach"/>: a pose depois do trecho, se chegou ao ponto e se o caminho está barrado (sem rota, ou gente na frente).</summary>
    public readonly record struct Approached(FinePose Pose, bool Arrived, bool Blocked);

    /// <summary>#255: o motor leva o corpo até o ponto fino (<paramref name="toX"/>, <paramref name="toY"/>, milésimos de célula) por <paramref name="elapsedMs"/> de mundo: o
    /// caminho é uma busca em largura pela MESMA regra do chão do passo do jogador (<see cref="PlayerGround.GroundRefusal"/>: parede em aresta, porta, canto),
    /// então passa pelas portas e nunca atravessa parede; o corpo anda do centro de uma célula ao da seguinte, à velocidade real do corpo
    /// (<see cref="SpeedMps"/>), e cada troca de célula passa por <see cref="PlayerGround.Step"/> como no andar do jogador. Determinístico: inteiros em milésimos e
    /// o tempo do mundo; a rota se refaz a cada trecho (a casa tem poucas células).</summary>
    public static Approached Approach(WorldState world, TickContext ctx, Npc npc, FinePose pose, long toX, long toY, long elapsedMs)
    {
        var goal = new CellCoord((int)Math.Floor(toX / (double)FinePose.PerCell), (int)Math.Floor(toY / (double)FinePose.PerCell));
        long x = pose.X, y = pose.Y, remaining = Math.Max(0, elapsedMs);
        int floor = PlayerGround.FloorOf(npc);
        var cache = new Dictionary<CellCoord, PlayerGround.Spot?>();
        PlayerGround.Spot? At(CellCoord c)
        {
            if (!cache.TryGetValue(c, out var spot)) cache[c] = spot = PlayerGround.At(world, c, floor);
            return spot;
        }

        for (int guard = 0; guard < 64; guard++)
        {
            var cell = new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell));
            if (cell == goal && x == toX && y == toY) return new Approached(pose with { X = x, Y = y, HeadingX = 0, HeadingY = 0 }, true, false);
            if (remaining <= 0) return new Approached(pose with { X = x, Y = y }, false, false);
            long wx, wy;
            CellCoord toward;
            if (cell == goal)
            {
                (wx, wy, toward) = (toX, toY, goal);
            }
            else if (Route(world, npc, floor, cell, goal, At) is not { } route) return new Approached(pose with { X = x, Y = y }, false, true);
            else if (route.Count == 0) // #1361: há um carro parado no ponto, e daqui não se chega mais perto
            {
                (wx, wy, toward) = (cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, cell);
                if (x == wx && y == wy) return new Approached(pose with { X = x, Y = y, HeadingX = 0, HeadingY = 0 }, true, false);
            }
            else
            {
                toward = route[0];
                // o ponto onde a rota cruza para a próxima célula: o meio da aresta (passo reto) ou o canto (diagonal). Dentro da célula atual a reta até ele nunca
                // sai dela; para entrar na vizinha de menor coordenada o ponto fica um milésimo para dentro dela
                int sx = toward.X - cell.X, sy = toward.Y - cell.Y;
                wx = sx > 0 ? toward.X * FinePose.PerCell : sx < 0 ? cell.X * FinePose.PerCell - 1 : x;
                wy = sy > 0 ? toward.Y * FinePose.PerCell : sy < 0 ? cell.Y * FinePose.PerCell - 1 : y;
                if (sx == 0) wx = cell.X * FinePose.PerCell + 500;
                if (sy == 0) wy = cell.Y * FinePose.PerCell + 500;
            }

            long dx = wx - x, dy = wy - y;
            double dist = Math.Sqrt((double)dx * dx + (double)dy * dy);
            double perMs = SpeedMps(world, npc, cell, toward) / world.Players.CellM * FinePose.PerCell / 1000.0; // milésimos de célula por ms
            double need = dist / Math.Max(perMs, 1e-9);
            bool finishes = need <= remaining;
            long nx = finishes ? wx : x + (long)Math.Round(dx * perMs * remaining / dist);
            long ny = finishes ? wy : y + (long)Math.Round(dy * perMs * remaining / dist);
            if (!TryEnter(world, ctx, npc, ref x, ref y, nx, ny)
                && !TryEnter(world, ctx, npc, ref x, ref y, nx, y)
                && !TryEnter(world, ctx, npc, ref x, ref y, x, ny))
                return new Approached(pose with { X = x, Y = y }, false, true);
            int hx = (int)Math.Round(dx * 1000 / dist), hy = (int)Math.Round(dy * 1000 / dist);
            pose = pose with { HeadingX = hx, HeadingY = hy };
            remaining = finishes ? remaining - (long)Math.Ceiling(need) : 0;
        }

        return new Approached(pose with { X = x, Y = y }, false, false);
    }

    /// <summary>Quantas células a busca abre antes de desistir. #684: com a cerca fechada, da porta da frente ao próprio quintal se dá a volta na fileira de casas:
    /// a célula a 9 de distância fica a 42 passos e a busca abre 4 700 (eram 4 000 no máximo).</summary>
    private const int MaxSearchCells = 12_000;

    /// <summary>Busca em largura de <paramref name="from"/> a <paramref name="to"/> pela regra do chão; devolve as células depois de <paramref name="from"/> até
    /// <paramref name="to"/>, ou nulo sem caminho. Vizinhas em ordem fixa (determinismo). #674: contorna o quintal cercado dos outros; só passa por um se parte dele, se vai a ele ou se não há outro caminho. #296: quem dirige desvia dos carros parados; se eles fecham a rua, passa como antes.
    /// #1361: com um carro parado em cima de <paramref name="to"/>, vai à célula livre mais perto dele; vazia = já está nela.</summary>
    internal static List<CellCoord>? Route(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at) =>
        Objects.DailyCar.ParkedAhead(world, npc, from, tight: false) is { Count: > 0 } parked ? Route(world, npc, floor, from, to, at, parked) ?? Squeeze(world, npc, floor, from, to, at)
        : RouteBy(world, npc, floor, from, to, at, floor == 0 ? Objects.ParkedCars.Of(world, npc, many: true) : default);

    /// <summary>#1418: quem dirige passa rente aos carros parados quando de longe não cabe; com um deles no ponto, para na célula livre mais perto. Nulo: não há por onde, e o carro espera onde está.</summary>
    private static List<CellCoord>? Squeeze(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at)
    {
        var parked = Objects.DailyCar.ParkedAhead(world, npc, from, tight: true)!;
        return Route(world, npc, floor, from, to, at, parked, beside: from != to && parked.Contains(to) ? Beside(world, from, to, at, parked.Contains) : null);
    }

    private static List<CellCoord>? RouteBy(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, Objects.ParkedCars cars) =>
        Route(world, npc, floor, from, to, at, null, cars: cars, beside: from != to && cars.At(to) ? Beside(world, from, to, at, cars.At) : null);

    /// <summary>#1361: as células livres em volta do carro parado em cima de <paramref name="to"/>, com a distância (ao quadrado) até ela; nulo se quem anda está dentro do mesmo carro.</summary>
    private static Dictionary<CellCoord, int>? Beside(WorldState world, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, Func<CellCoord, bool> car)
    {
        var beside = new Dictionary<CellCoord, int>();
        var seen = new HashSet<CellCoord> { to };
        var queue = new Queue<CellCoord>([to]);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (seen.Contains(next) || PlayerGround.GroundRefusal(world, 0, null, cell, next, at) is not null) continue;
                    if (!car(next)) { beside[next] = (next.X - to.X) * (next.X - to.X) + (next.Y - to.Y) * (next.Y - to.Y); continue; }
                    if (next == from) return null;
                    seen.Add(next);
                    queue.Enqueue(next);
                }
        }
        return beside;
    }

    /// <summary>A mesma busca, sem pisar em <paramref name="blocked"/>. Com <paramref name="maxSteps"/>, só as rotas de até tantos passos: a célula que não chega a <paramref name="to"/> dentro deles nem entra na fila.
    /// A rota achada é a mesma da busca inteira: quem descobre uma célula que fica também fica, então a ordem da fila não muda. <paramref name="hops"/> diz se o corpo pula cerca; nulo = pergunta a ele (<see cref="Escape.Hops"/>).</summary>
    internal static List<CellCoord>? Route(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, IReadOnlySet<CellCoord>? blocked, int maxSteps = int.MaxValue, bool? hops = null, Objects.ParkedCars cars = default, IReadOnlyDictionary<CellCoord, int>? beside = null)
    {
        bool met = false, over = hops ?? floor == 0 && Escape.Hops(world, npc);
        return Search(world, npc, floor, from, to, at, blocked, maxSteps, skirt: true, over, cars, beside, ref met) ?? (met ? Search(world, npc, floor, from, to, at, blocked, maxSteps, skirt: false, over, cars, beside, ref met) : null);
    }

    private static List<CellCoord>? Search(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, IReadOnlySet<CellCoord>? blocked, int maxSteps, bool skirt, bool hops, Objects.ParkedCars cars, IReadOnlyDictionary<CellCoord, int>? beside, ref bool met)
    {
        if (Far(from, to)) return FarSearch(world, npc, floor, from, to, at, blocked, maxSteps, skirt, hops, cars, beside, ref met); // #1369
        long? leaves = skirt ? StreetRoutes.YardOwnerAt(world, from) : null, enters = skirt ? StreetRoutes.YardOwnerAt(world, to) : null;
        bool dry = skirt && floor == 0 && !hops && !Wets(world, from) && !Wets(world, to); // #1505: a ponte fica ao lado: só entra no rio se não há caminho seco
        var own = npc.Interior?.Building;
        var (previous, queue) = (_previous ?? [], _queue ?? new()); // #296 (custo): a busca corre em cada saída de carro: as tabelas são as da busca anterior
        (_previous, _queue) = (null, null);
        previous.Clear();
        queue.Clear();
        previous[from] = from;
        queue.Enqueue(from);
        bool found = from == to;
        int nearest = int.MaxValue, best = beside is { Count: > 0 } ? beside.Values.Min() : -1; // #1361: a mais perto do alvo entre as que se alcançam; a primeira achada, de rota mais curta
        var end = to;
        if (beside?.TryGetValue(from, out nearest) == true) (end, found) = (from, nearest == best);
        else nearest = int.MaxValue;
        int steps = 0, level = 1; // os passos até as vizinhas da célula da vez, e quantas células deste passo ainda estão na fila
        while (!found && queue.Count > 0 && previous.Count < MaxSearchCells)
        {
            if (level-- == 0) (steps, level) = (steps + 1, queue.Count - 1);
            var cell = queue.Dequeue();
            for (int dy = -1; dy <= 1 && !found; dy++)
                for (int dx = -1; dx <= 1 && !found; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (previous.ContainsKey(next) || blocked?.Contains(next) == true || steps + 1 + Math.Max(Math.Abs(to.X - next.X), Math.Abs(to.Y - next.Y)) > (long)maxSteps || PlayerGround.GroundRefusal(world, floor, own, cell, next, at, hops) is not null || cars.Bar(cell, next)) continue;
                    if (dry && Wets(world, next) || skirt && floor == 0 && !hops && StreetRoutes.OthersYard(world, npc, next) && StreetRoutes.YardOwnerAt(world, next) is var yard && yard != leaves && yard != enters)
                    {
                        met = true;
                        continue;
                    }
                    previous[next] = cell;
                    queue.Enqueue(next);
                    if (beside is not null)
                    {
                        if (!beside.TryGetValue(next, out int far) || far >= nearest) continue;
                        (end, nearest, found) = (next, far, far == best);
                        continue;
                    }
                    found = next == to; // quem chega primeiro a uma célula fica com ela: o caminho já é este
                }
        }

        List<CellCoord>? path = null;
        if (found || nearest != int.MaxValue)
        {
            path = [];
            for (var c = end; c != from; c = previous[c]) path.Add(c);
            path.Reverse();
        }

        bool gaveUp = path is null && queue.Count > 0; // #1369: parou no limite, não por falta de passagem
        (_previous, _queue) = (previous, queue);
        return gaveUp ? FarSearch(world, npc, floor, from, to, at, blocked, maxSteps, skirt, hops, cars, beside, ref met) : path;
    }

    /// <summary>#1461: tudo a que ele chega a pé de <paramref name="from"/>, até onde a busca de <c>Route</c> vai.</summary>
    internal static HashSet<CellCoord> Spread(WorldState world, Npc npc, CellCoord from)
    {
        int floor = PlayerGround.FloorOf(npc);
        bool hops = floor == 0 && Escape.Hops(world, npc);
        var own = npc.Interior?.Building;
        var cars = floor == 0 ? Objects.ParkedCars.Of(world, npc, many: true) : default;
        var seen = new HashSet<CellCoord> { from };
        var queue = new Queue<CellCoord>([from]);
        while (queue.Count > 0 && seen.Count < MaxSearchCells)
        {
            var cell = queue.Dequeue();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (new CellCoord(cell.X + dx, cell.Y + dy) is var next && !seen.Contains(next)
                        && PlayerGround.GroundRefusal(world, floor, own, cell, next, c => PlayerGround.At(world, c, floor), hops) is null && !cars.Bar(cell, next))
                    {
                        seen.Add(next);
                        queue.Enqueue(next);
                    }
        }
        return seen;
    }

    [ThreadStatic] private static Dictionary<CellCoord, CellCoord>? _previous;
    [ThreadStatic] private static Queue<CellCoord>? _queue;

    /// <summary>O caminho de <c>Route</c> até <paramref name="to"/> existe e cabe em <paramref name="maxM"/> metros? A mesma busca, sem
    /// abrir as células de onde a volta já passaria disso (quem está atrás de uma parede fazia a busca varrer a rua toda).</summary>
    internal static bool Reaches(WorldState world, Npc npc, int floor, CellCoord from, CellCoord to, Func<CellCoord, PlayerGround.Spot?> at, double maxM)
    {
        double cellM = Math.Max(0.1, world.Players.CellM);
        if (from == to) return true;
        if (Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) * cellM > maxM) return false;
        var own = npc.Interior?.Building;
        bool hops = floor == 0 && Escape.Hops(world, npc);
        var cars = floor == 0 ? Objects.ParkedCars.Of(world, npc, many: true) : default;
        var beside = cars.At(to) ? Beside(world, from, to, at, cars.At) : null; // #1361: ao lado do carro em que o outro está já vale
        if (beside?.ContainsKey(from) == true) return true;
        var seen = new HashSet<CellCoord> { from };
        var queue = new Queue<(CellCoord Cell, int Steps)>();
        queue.Enqueue((from, 0));
        while (queue.Count > 0 && seen.Count < MaxSearchCells)
        {
            var (cell, steps) = queue.Dequeue();
            if (++steps * cellM > maxM) return false; // a fila sai por distância: daqui em diante tudo é longe
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (seen.Contains(next) || PlayerGround.GroundRefusal(world, floor, own, cell, next, at, hops) is not null || cars.Bar(cell, next)) continue;
                    if (next == to || beside?.ContainsKey(next) == true) return true;
                    seen.Add(next);
                    queue.Enqueue((next, steps));
                }
        }

        return false;
    }
}
