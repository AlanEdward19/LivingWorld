using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>A reta que contorna os quintais cercados do caminho (#674): as células, em ordem, das duas pontas inclusive, e o que a volta custa a mais.</summary>
internal sealed class BentLine
{
    public int[] Cells = [];
    public double Extra;
    public int OffNet;
}

// #674 (AD-428): a cerca do quintal vale para quem anda. O quintal fica atrás da casa e tem um portão só (#684), então para quem passa ele é beco sem
// saída, da própria família ou não. A rede de caminhos não anda por ele, a reta que o cruzaria dá a volta e quem está nele sai pelo portão. O passo do
// jogador lê a mesma cerca (<c>FenceBetween</c>). Função pura dos prédios, como os obstáculos.
public static partial class StreetRoutes
{
    /// <summary>O tipo (<c>StreetRouteState.Kind</c>) da célula de quintal cercado; 0 é livre, 1 e 2 são prédio.</summary>
    internal const byte Fenced = 3;

    /// <summary>O peso de um passo, em passos de chão livre, no contorno: a casa solta se rodeia, a colada se passa por cima se a volta é longa, e o
    /// quintal só quando não há outro jeito (ninguém fica preso).</summary>
    private const double SolidStep = 40, GluedStep = 12, FencedStep = 400;

    /// <summary>Quanto o contorno pode sair da caixa do trecho, em células: a fileira de casas mais comprida cabe.</summary>
    private const int BendMargin = 32;

    /// <summary>O prédio dono do quintal cercado em <paramref name="cell"/>; nulo fora de quintal, sem a rua de verdade ou com a regra desligada.</summary>
    internal static long? YardOwnerAt(WorldState world, CellCoord cell)
    {
        if (!world.StreetsOn) return null;
        var state = StateOf(world);
        int i = Index(state, cell);
        return i >= 0 && state.Kind[i] == Fenced ? state.OwnerId[state.YardOwner[i]] : null;
    }

    /// <summary>A célula é quintal cercado de uma casa que não é a da pessoa.</summary>
    internal static bool OthersYard(WorldState world, Npc npc, CellCoord cell) =>
        YardOwnerAt(world, cell) is { } owner && !(npc.Household is { } h && world.FindHousehold(h)?.Dwelling?.Value == owner);

    /// <summary>Marca os quintais dos prédios que são obstáculo hoje.</summary>
    private static void MarkYards(WorldState world, StreetRouteState state, long tick)
    {
        state.YardOwner.Clear();
        var yards = YardMap.Of(world, tick).Fenced;
        if (yards.Count == 0) return;
        var index = new Dictionary<long, int>();
        for (int k = 1; k < state.OwnerId.Length; k++) index[state.OwnerId[k]] = k;
        foreach (var (cell, owner) in yards)
        {
            int i = Index(state, cell);
            if (i < 0 || state.Owner[i] != 0 || !index.TryGetValue(owner, out int k)) continue;
            state.Kind[i] = Fenced;
            state.YardOwner[i] = k;
        }
    }

    /// <summary>O lugar fechado de que a célula faz parte: a planta do prédio, ou o cercado (negativo); 0 na rua. #684: a casa e o quintal dela são dois
    /// lugares: entre um e outro se vai pela porta da frente e pelo portão.</summary>
    private static int PropertyOf(StreetRouteState state, int cell) =>
        state.Owner[cell] is var owner && owner != 0 ? owner : state.Kind[cell] == Fenced ? -state.YardPart[cell] : 0;

    private static bool SameYards(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++) if ((a[i] == Fenced) != (b[i] == Fenced)) return false;
        return true;
    }

    /// <summary>O contorno guardado da reta de <paramref name="a"/> a <paramref name="b"/>: a ida e a volta são o mesmo caminho.</summary>
    private static BentLine Bend(StreetRouteState state, int a, int b, out bool backward)
    {
        backward = a > b;
        if (backward) (a, b) = (b, a);
        long key = ((long)a << 32) | (uint)b;
        if (state.Bends.TryGetValue(key, out var known)) return known;
        if (state.Bends.Count >= MaxCachedPairs) state.Bends.Clear();
        return state.Bends[key] = MakeBend(state, a, b);
    }

    private static double BendExtra(StreetRouteState state, int a, int b) => Bend(state, a, b, out _).Extra;

    /// <summary>O que as voltas das duas pontas (até a rede e dela ao destino) somam ao custo.</summary>
    private static double Detours(StreetRouteState state, int a, int e, bool first, int x, int b, bool last) =>
        (first ? BendExtra(state, a, e) : 0) + (last ? BendExtra(state, x, b) : 0);

    private static int OffNetOf(StreetRouteState state, int a, int b, (double Cost, int Water, int OffNet, bool Yard) line) =>
        line.Yard ? Bend(state, a, b, out _).OffNet : line.OffNet;

    private static BentLine MakeBend(StreetRouteState state, int a, int b)
    {
        var straight = new List<int>();
        StraightCells(state, a, b, straight, all: true);
        var cells = new List<int> { a };
        double extra = 0;
        for (int i = 1; i < straight.Count; i++)
        {
            if (state.Kind[straight[i]] != Fenced) { cells.Add(straight[i]); continue; }
            // o trecho: da última célula livre antes do quintal até a primeira livre depois; as casas coladas a ele entram na volta
            int from = i - 1;
            while (from > 0 && state.Kind[straight[from]] != 0) { from--; cells.RemoveAt(cells.Count - 1); }
            int to = i;
            List<int> around;
            double length;
            while (true)
            {
                do to++; while (to < straight.Count - 1 && state.Kind[straight[to]] != 0);
                to = Math.Min(to, straight.Count - 1);
                (around, length) = Around(state, straight[from], straight[to]);
                // a célula livre entre dois quintais sem saída: a volta passa também o próximo
                if (to == straight.Count - 1 || !around.Exists(c => state.Kind[c] == Fenced)) break;
            }
            for (int k = 1; k < around.Count; k++) cells.Add(around[k]);
            double dx = straight[to] % state.W - straight[from] % state.W, dy = straight[to] / state.W - straight[from] / state.W;
            extra += Math.Max(0, length - Math.Sqrt(dx * dx + dy * dy)) * (state.Terrain[straight[from]] + state.Terrain[straight[to]]) / 2.0;
            i = to;
        }
        int off = 0;
        foreach (int c in cells) if (state.Kind[c] is 0 or Fenced && !state.Net[c] && !state.Water[c]) off++;
        return new BentLine { Cells = [.. cells], Extra = extra * state.Base, OffNet = off };
    }

    /// <summary>O caminho a pé mais curto entre duas células que rodeia casas e quintais (A* de oito vizinhos, sem cortar a quina da cerca), preferindo o
    /// chão pisado; empate pela célula. Sempre há um: o que está fechado custa muito, não é proibido.</summary>
    private static (List<int> Cells, double Length) Around(StreetRouteState state, int from, int to)
    {
        int w = state.W, h = state.H;
        int fx = from % w, fy = from / w, tx = to % w, ty = to / w;
        int x0 = Math.Max(0, Math.Min(fx, tx) - BendMargin), x1 = Math.Min(w - 1, Math.Max(fx, tx) + BendMargin);
        int y0 = Math.Max(0, Math.Min(fy, ty) - BendMargin), y1 = Math.Min(h - 1, Math.Max(fy, ty) + BendMargin);
        int stamp = ++state.Stamp;
        if (stamp == int.MaxValue) { Array.Clear(state.Seen); state.Stamp = stamp = 1; }
        var r = state.Rules;
        double unit = Math.Min(1000, Math.Min(Math.Min(r.TrailPm, r.DirtPm), Math.Min(r.GravelPm, r.StonePm))) / 1000.0;
        double Left(int x, int y)
        {
            int dx = Math.Abs(x - tx), dy = Math.Abs(y - ty);
            return unit * (Math.Max(dx, dy) + 0.41421356237309515 * Math.Min(dx, dy));
        }
        double Weight(int c) => state.Kind[c] switch { 0 => state.Wade[c] ? 4 : state.Factor[c], 1 => SolidStep, 2 => GluedStep, _ => FencedStep };
        int size = 0;
        state.Seen[from] = stamp; state.G[from] = 0; state.Prev[from] = -1;
        Push(state, ref size, Left(fx, fy), from);
        while (size > 0)
        {
            double f = state.HeapKey[0];
            int at = Pop(state, ref size);
            if (at == to) break;
            int x = at % w, y = at / w;
            double g = state.G[at];
            if (f > g + Left(x, y) + 1e-9) continue;
            double here = Weight(at);
            foreach (var (dx, dy, len) in Steps)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < x0 || ny < y0 || nx > x1 || ny > y1) continue;
                if (dx != 0 && dy != 0 && (state.Kind[y * w + nx] != 0 || state.Kind[ny * w + x] != 0)) continue;
                int n = ny * w + nx;
                double c = g + len * (here + Weight(n)) * 0.5;
                if (Pulled(state, at, n)) c += FencedStep; // #684: por dentro do quintal, só se não há outro jeito, e aí pelo portão
                if (state.Seen[n] == stamp && c >= state.G[n]) continue;
                state.Seen[n] = stamp; state.G[n] = c; state.Prev[n] = at;
                Push(state, ref size, c + Left(nx, ny), n);
            }
        }
        var cells = new List<int>();
        double length = 0;
        for (int c = to; c >= 0; c = state.Prev[c])
        {
            if (cells.Count > 0) length += cells[^1] % w != c % w && cells[^1] / w != c / w ? Math.Sqrt(2) : 1;
            cells.Add(c);
        }
        cells.Reverse();
        return (cells, length);
    }

    /// <summary>A reta entre duas células cruza um quintal cercado.</summary>
    private static bool CrossesYard(StreetRouteState state, int a, int b) => state.YardOwner.Count > 0 && Line(state, a, b).Yard;
}
