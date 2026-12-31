using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

// #684: a cerca do quintal como aresta e o portão. Todo lado de quintal que não dá para a própria casa nem para o mesmo quintal é cerca; cada cercado tem um
// portão só, no lado que dá para a rua mais perto da porta da frente. O que ficou fechado atrás de quintais (chão livre ou outro quintal) ganha um portão para
// o vizinho que já tem saída: de todo lugar cercado se sai, também de um que nasceu em volta de alguém. Função pura do mapa e dos prédios, como o quintal.
public static partial class StreetRoutes
{
    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>O passo de <paramref name="from"/> a <paramref name="to"/> (vizinhas) pula a cerca de um quintal, ou corta a quina dela? O lado do portão é livre.
    /// A mesma resposta para o jogador, para quem anda passo a passo e para a rota.</summary>
    internal static bool FenceBetween(WorldState world, CellCoord from, CellCoord to)
    {
        if (!world.StreetsOn) return false;
        var state = StateOf(world);
        if (state.YardPart.Count == 0) return false;
        int a = Index(state, from), b = Index(state, to);
        if (a < 0 || b < 0 || state.Owner[a] != 0 || state.Owner[b] != 0) return false; // entrar e sair de prédio é da regra da parede
        if (from.X == to.X || from.Y == to.Y) return Pulled(state, a, b);
        int c = Index(state, new CellCoord(to.X, from.Y)), d = Index(state, new CellCoord(from.X, to.Y));
        return Pulled(state, a, c) || Pulled(state, c, b) || Pulled(state, a, d) || Pulled(state, d, b);
    }

    /// <summary>Há algum quintal cercado no mundo?</summary>
    internal static bool AnyYard(WorldState world) => world.StreetsOn && StateOf(world).YardPart.Count > 0;

    /// <summary>Há quintal cercado na célula ou nas oito em volta? Longe deles (quase sempre) o passo não pergunta mais nada.</summary>
    internal static bool YardsAround(WorldState world, CellCoord at)
    {
        if (!world.StreetsOn) return false;
        var state = StateOf(world);
        if (state.YardOwner.Count == 0) return false;
        for (int y = Math.Max(0, at.Y - 1); y <= Math.Min(state.H - 1, at.Y + 1); y++)
            for (int x = Math.Max(0, at.X - 1); x <= Math.Min(state.W - 1, at.X + 1); x++)
                if (state.Kind[y * state.W + x] == Fenced) return true;
        return false;
    }

    /// <summary>Os portões do quintal do prédio <paramref name="building"/>: a célula do quintal e a do outro lado da cerca, em ordem fixa.</summary>
    internal static IReadOnlyList<LotGate> GatesOf(WorldState world, long building)
    {
        if (!world.StreetsOn) return [];
        var state = StateOf(world);
        List<LotGate>? gates = null;
        foreach (long gate in state.Gates.Order())
        {
            int a = (int)(gate >> 32), b = (int)(gate & uint.MaxValue);
            if (state.YardOwner.TryGetValue(a, out int k) && state.OwnerId[k] == building) (gates ??= []).Add(new LotGate(At(a), At(b)));
            if (state.YardOwner.TryGetValue(b, out k) && state.OwnerId[k] == building) (gates ??= []).Add(new LotGate(At(b), At(a)));
        }
        return gates ?? (IReadOnlyList<LotGate>)[];
        CellCoord At(int c) => new(c % state.W, c / state.W);
    }

    private static long GateKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

    /// <summary>A aresta entre duas células vizinhas é cerca sem portão. O lado que encosta em prédio é da regra da parede.</summary>
    internal static bool Pulled(StreetRouteState state, int a, int b)
    {
        if (state.Kind[a] != Fenced && state.Kind[b] != Fenced) return false;
        if (state.Owner[a] != 0 || state.Owner[b] != 0) return false;
        return state.YardPart.GetValueOrDefault(a) != state.YardPart.GetValueOrDefault(b) && !state.Gates.Contains(GateKey(a, b));
    }

    /// <summary>O passo em diagonal da rede entre dois lugares fechados que se tocam pela quina, um deles quintal: não há vão, e a rede não passa ali.</summary>
    private static bool Pinched(StreetRouteState state, int cell, int dx, int dy) =>
        dx != 0 && dy != 0 && state.Kind[cell + dx] is var a && state.Kind[cell + dy * state.W] is var b && a != 0 && b != 0 && (a == Fenced || b == Fenced);

    /// <summary>O passo em diagonal que corta a quina de uma cerca vira dois retos, pelo lado livre dela (como o jogador, que ali também não passa).</summary>
    private static void RoundCorners(StreetRouteState state, List<int> walk)
    {
        if (state.YardPart.Count == 0) return;
        for (int i = walk.Count - 1; i > 0; i--)
        {
            int from = walk[i - 1], to = walk[i], w = state.W, side = from / w * w + to % w, other = to / w * w + from % w;
            if (side == from || side == to) continue; // passo reto
            bool cut = Pulled(state, from, side) || Pulled(state, side, to), cutOther = Pulled(state, from, other) || Pulled(state, other, to);
            if (cut != cutOther) walk.Insert(i, cut ? other : side);
        }
    }

    /// <summary>Separa os cercados, acha o que tem saída para a rua e abre um portão em cada um.</summary>
    private static void OpenGates(StreetRouteState state)
    {
        state.YardPart.Clear();
        state.Gates.Clear();
        state.YardGate = [];
        if (state.YardOwner.Count == 0) return;
        int w = state.W, n = state.Kind.Length;
        var yards = state.YardOwner.Keys.Order().ToArray();
        var queue = new Queue<int>();
        int parts = 0;
        foreach (int start in yards)
        {
            if (!state.YardPart.TryAdd(start, parts + 1)) continue;
            parts++;
            queue.Enqueue(start);
            while (queue.TryDequeue(out int at))
                foreach (var (dx, dy) in Sides)
                    if (Next(at, dx, dy) is var next && next >= 0 && state.Kind[next] == Fenced && state.YardOwner[next] == state.YardOwner[start]
                        && state.YardPart.TryAdd(next, parts)) queue.Enqueue(next);
        }

        // o chão livre em pedaços; o maior é a rua (empate: o primeiro na ordem do mapa)
        if (state.Region.Length != n) state.Region = new int[n]; else Array.Clear(state.Region);
        int regions = 0, street = 0, largest = 0;
        for (int start = 0; start < n; start++)
        {
            if (state.Region[start] != 0 || state.Kind[start] != 0) continue;
            int size = 0;
            state.Region[start] = ++regions;
            queue.Enqueue(start);
            while (queue.TryDequeue(out int at))
            {
                size++;
                foreach (var (dx, dy) in Sides)
                    if (Next(at, dx, dy) is var next && next >= 0 && state.Region[next] == 0 && state.Kind[next] == 0)
                    {
                        state.Region[next] = regions;
                        queue.Enqueue(next);
                    }
            }
            if (size > largest) (largest, street) = (size, regions);
        }

        // lugares: 1..regions o chão livre, daí em diante os cercados. Cada volta liga ao que já tem saída: primeiro os quintais que dão para ele, depois o chão fechado
        // que encosta num quintal ligado, e só então o quintal que só encosta em outro quintal
        state.YardGate = new (int, int)[parts + 1];
        Array.Fill(state.YardGate, (-1, -1));
        var open = new bool[regions + parts + 1];
        if (street > 0) open[street] = true;
        while (Join(fromYard: true, toYard: false) || Join(fromYard: false, toYard: true) || Join(fromYard: true, toYard: true)) { }

        int Next(int at, int dx, int dy)
        {
            int x = at % w + dx, y = at / w + dy;
            return (uint)x < (uint)w && (uint)y < (uint)state.H ? y * w + x : -1;
        }

        int PlaceOf(int cell) => state.Kind[cell] == Fenced ? regions + state.YardPart[cell] : state.Region[cell];

        bool Join(bool fromYard, bool toYard)
        {
            var best = new SortedDictionary<int, (long Cost, int From, int To)>();
            foreach (int yard in yards)
                foreach (var (dx, dy) in Sides)
                {
                    int other = Next(yard, dx, dy);
                    if (other < 0 || state.Owner[other] != 0) continue;
                    var (from, to) = fromYard ? (yard, other) : (other, yard);
                    if ((state.Kind[from] == Fenced) != fromYard || (state.Kind[to] == Fenced) != toYard) continue;
                    int place = PlaceOf(from);
                    if (open[place] || !open[PlaceOf(to)]) continue;
                    long cost = Far(yard, other) + (state.Water[other] ? 1_000_000 : 0);
                    if (!best.TryGetValue(place, out var known) || (cost, from, to).CompareTo(known) < 0) best[place] = (cost, from, to);
                }
            foreach (var (place, (_, from, to)) in best)
            {
                open[place] = true;
                state.Gates.Add(GateKey(from, to));
                if (fromYard) state.YardGate[place - regions] = (from, to);
            }
            return best.Count > 0;
        }

        // do lado de fora do portão até a frente da casa (ao quadrado): o morador dá a menor volta
        long Far(int yard, int other)
        {
            int door = state.Door[state.YardOwner[yard]];
            if (door < 0) return 0;
            long dx = other % w - door % w, dy = other / w - door / w;
            return dx * dx + dy * dy;
        }
    }

    /// <summary>De uma célula de quintal até a primeira fora de quintal, pelo portão (e pelo do vizinho, se o quintal só dá para ele): devolve essa célula,
    /// soma o custo do trecho e, com <paramref name="walk"/>, as células dele.</summary>
    private static int ByGate(StreetRouteState state, int cell, Action<int>? walk, ref double cost, bool stairs = false)
    {
        while (state.Kind[cell] == Fenced && state.YardGate[state.YardPart[cell]] is { Out: >= 0 } gate)
        {
            cost += Movement(state, cell, gate.In) + Movement(state, gate.In, gate.Out);
            if (walk is not null) foreach (int c in InYard(state, cell, gate.In, stairs)) walk(c);
            cell = gate.Out;
        }
        walk?.Invoke(cell);
        return cell;
    }

    /// <summary>O caminho a pé de <paramref name="from"/> a <paramref name="to"/> por dentro do mesmo cercado, das duas células inclusive.</summary>
    private static List<int> InYard(StreetRouteState state, int from, int to, bool stairs = false)
    {
        var previous = new Dictionary<int, int> { [to] = to };
        var queue = new Queue<int>();
        queue.Enqueue(to);
        while (!previous.ContainsKey(from) && queue.TryDequeue(out int at))
            for (int k = 0; k < (stairs ? 4 : 8); k++) // #660: também em diagonal, sem cortar a quina da cerca
            {
                var (dx, dy) = k < 4 ? Sides[k] : ((k & 1) * 2 - 1, (k & 2) - 1);
                int x = at % state.W + dx, y = at / state.W + dy, next = y * state.W + x;
                if (Same(x, y) && (k < 4 || (Same(x, y - dy) && Same(x - dx, y))) && previous.TryAdd(next, at)) queue.Enqueue(next);
            }
        if (!previous.ContainsKey(from)) return [from, to];
        var walk = new List<int> { from };
        for (int c = from; c != to;) walk.Add(c = previous[c]);
        return walk;

        bool Same(int x, int y) => (uint)x < (uint)state.W && (uint)y < (uint)state.H && state.Kind[y * state.W + x] == Fenced
            && state.YardPart[y * state.W + x] == state.YardPart[to];
    }
}
