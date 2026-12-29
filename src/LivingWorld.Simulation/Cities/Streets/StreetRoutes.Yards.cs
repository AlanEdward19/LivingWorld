using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>A reta que contorna os quintais cercados do caminho (#674): as células, em ordem, das duas pontas inclusive, e o que a volta custa a mais.</summary>
internal sealed class BentLine
{
    /// <summary>A primeira célula e a última; entre elas, um byte por passo (cada célula encosta na anterior), e não quatro por célula: há milhares guardadas.</summary>
    public int From, To;
    public byte[] Steps = [];

    /// <summary>As células, em ordem, na grade de <paramref name="w"/> colunas (para conferir; quem anda soma os passos sem alocar).</summary>
    public int[] CellsOf(int w)
    {
        var cells = new int[Steps.Length + 1];
        cells[0] = From;
        for (int i = 0; i < Steps.Length; i++) cells[i + 1] = cells[i] + StreetRoutes.StepOf(Steps[i], w);
        return cells;
    }

    public double Extra;
    public int OffNet;
    /// <summary>As células d'água que a volta vadeia (sem as pontas, como na reta): as dela, não as da reta que ela substitui.</summary>
    public int Water;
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

    /// <summary>Marca os quintais dos prédios que são obstáculo hoje. Falso se nenhum prédio nasceu, saiu ou mudou desde a última vez: as cercas e os
    /// portões guardados continuam valendo (a virada do mês quase sempre).</summary>
    private static bool MarkYards(WorldState world, StreetRouteState state, long tick)
    {
        var layout = world.CityRules.EffectiveLayout();
        ulong built = 0;
        foreach (var b in world.Buildings)
        {
            if (b.Position is not { } p || b.CompletedAtTick > tick) continue;
            built = StableHash.Mix(unchecked((long)built) ^ b.Id.Value) ^ StableHash.Mix(((long)p.X << 32) ^ p.Y);
            built = StableHash.Mix(unchecked((long)built) ^ (b.CroftCells is { } croft ? croft + 1L : 0) ^ ((long)b.BuildingTypeId << 32) ^ ((long)(b.Orientation ?? -1) << 20));
            built = StableHash.Mix(unchecked((long)built) ^ (b.Shape is { } shape ? ((long)shape.Width << 32) ^ shape.Depth ^ ((long)(shape.Plan is { } plan ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(plan) : 0) << 6) : 0));
            if (world.FindCity(b.City) is { } city) built = StableHash.Mix(unchecked((long)built) ^ ((long)city.Location.X << 32) ^ city.Location.Y);
        }

        if (state.YardLayout is { } known && state.YardStamp == built && known == layout)
        {
            foreach (int cell in state.YardOwner.Keys) state.Kind[cell] = Fenced;
            return false;
        }

        (state.YardLayout, state.YardStamp) = (layout, built);
        state.YardOwner.Clear();
        var yards = YardMap.Of(world, tick).Fenced;
        if (yards.Count == 0) return true;
        var index = new Dictionary<long, int>();
        for (int k = 1; k < state.OwnerId.Length; k++) index[state.OwnerId[k]] = k;
        foreach (var (cell, owner) in yards)
        {
            int i = Index(state, cell);
            if (i < 0 || state.Owner[i] != 0 || !index.TryGetValue(owner, out int k)) continue;
            state.Kind[i] = Fenced;
            state.YardOwner[i] = k;
        }

        return true;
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
        var bend = MakeBend(state, a, b);
        int size = bend.Steps.Length / 4 + BendOverhead;
        if (state.BendSize + size > state.BendLimit) ClearBends(state);
        state.BendSize += size;
        return state.Bends[key] = bend;
    }

    /// <summary>O teto de memória dos contornos guardados, em inteiros de 4 bytes (8 MB): os passos de cada um mais o que o objeto, o vetor e a
    /// entrada na tabela ocupam. Cheio, esvazia: o contorno é função pura do mundo e sai igual.</summary>
    internal const int MaxBendSize = 2_000_000;
    private const int BendOverhead = 32, SkirtOverhead = 10;

    internal static void ClearBends(StreetRouteState state)
    {
        state.Bends.Clear();
        state.Skirts.Clear();
        state.SkirtSteps.Clear();
        state.BendSize = 0;
    }

    /// <summary>A água da reta, ou nenhuma se ela cruza quintal: a volta vadeia as células dela, que podem ser menos. É o piso.</summary>
    private static int LeastWater((double Cost, int Water, int OffNet, bool Yard) line) => line.Yard ? 0 : line.Water;

    private static int WaterOf(StreetRouteState state, int a, int b, (double Cost, int Water, int OffNet, bool Yard) line) =>
        line.Yard ? Bend(state, a, b, out _).Water : line.Water;

    /// <summary>Um teto de custo mais vau da reta como se anda, sem procurar a volta: a reta livre ou a volta já guardada; nulo sem ela.</summary>
    private static double? LineCeiling(StreetRouteState state, int a, int b, (double Cost, int Water, int OffNet, bool Yard) line)
    {
        if (!line.Yard) return line.Cost + line.Water * state.FordPerCell;
        long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        return state.Bends.TryGetValue(key, out var bent) ? line.Cost + bent.Extra + bent.Water * state.FordPerCell : null;
    }

    /// <summary>Um teto da ida pela rede de caminhos entre as soleiras, só com leituras: o trecho nunca custa mais que ir de uma ponta a um marco e dele à
    /// outra (a desigualdade triangular). A tabela dos marcos é a que a busca pela rede usa, feita uma vez por rede. Nulo sem rede, entre pedaços dela
    /// sem ligação, se ela vadeia água (o vau do trecho só se sabe andando) ou se chegar a ela pede uma volta não guardada.</summary>
    private static double? NetCeiling(StreetRouteState state, int a, int b)
    {
        if (!state.AnyNet || a == b || (state.NetWades && state.FordPerCell > 0)) return null;
        int e = state.Entry[a], x = state.Entry[b];
        if (e < 0 || x < 0) return null;
        if (state.Comp[e] < 0 || state.Comp[e] != state.Comp[x]) return null;
        if (LineCeiling(state, a, e, Line(state, a, e)) is not { } first || LineCeiling(state, x, b, Line(state, x, b)) is not { } last) return null;
        if (e == x) return first + last;
        var table = LandmarkTable(state);
        int all = state.LmCells.Length, ne = state.NetId[e] * all, nx = state.NetId[x] * all;
        double leg = double.PositiveInfinity;
        for (int k = 0; k < all; k++) leg = Math.Min(leg, table[ne + k] + table[nx + k]);
        return double.IsPositiveInfinity(leg) ? null : first + leg + Math.Max(0, state.Alt[x] - state.Alt[e]) * state.AltWeight + AStarStep + last;
    }

    private static double BendExtra(StreetRouteState state, int a, int b) => Bend(state, a, b, out _).Extra;

    /// <summary>O que as voltas das duas pontas (até a rede e dela ao destino) somam ao custo.</summary>
    private static double Detours(StreetRouteState state, int a, int e, bool first, int x, int b, bool last) =>
        (first ? BendExtra(state, a, e) : 0) + (last ? BendExtra(state, x, b) : 0);

    private static int OffNetOf(StreetRouteState state, int a, int b, (double Cost, int Water, int OffNet, bool Yard) line) =>
        line.Yard ? Bend(state, a, b, out _).OffNet : line.OffNet;

    private static BentLine MakeBend(StreetRouteState state, int a, int b)
    {
        var (straight, cells, around) = (state.BendLine, state.BendCells, state.BendAround); // listas de trabalho: só o contorno pronto se guarda
        straight.Clear();
        cells.Clear();
        WalkCells(state, state.W, a, b, straight); // #660: o passo em diagonal, como na reta livre
        for (int i = straight.Count - 1; i > 0; i--) // #684: entre dois lugares fechados que se tocam pela quina não há vão: a reta cruza o quintal ali
        {
            int from = straight[i - 1], dx = straight[i] % state.W - from % state.W, dy = straight[i] / state.W - from / state.W;
            if (Pinched(state, from, dx, dy)) straight.Insert(i, state.Kind[from + dx] == Fenced ? from + dx : from + dy * state.W);
        }
        cells.Add(a);
        double extra = 0;
        for (int i = 1; i < straight.Count; i++)
        {
            if (state.Kind[straight[i]] != Fenced) { cells.Add(straight[i]); continue; }
            // o trecho: da última célula livre antes do quintal até a primeira livre depois; as casas coladas a ele entram na volta
            int from = i - 1;
            while (from > 0 && state.Kind[straight[from]] != 0) { from--; cells.RemoveAt(cells.Count - 1); }
            int to = i;
            double length;
            while (true)
            {
                do to++; while (to < straight.Count - 1 && state.Kind[straight[to]] != 0);
                to = Math.Min(to, straight.Count - 1);
                length = SkirtOf(state, straight[from], straight[to], around);
                // a célula livre entre dois quintais sem saída: a volta passa também o próximo
                if (to == straight.Count - 1 || !AnyFenced(state, around)) break;
            }
            for (int k = 1; k < around.Count; k++) cells.Add(around[k]);
            double dx = straight[to] % state.W - straight[from] % state.W, dy = straight[to] / state.W - straight[from] / state.W;
            extra += Math.Max(0, length - Math.Sqrt(dx * dx + dy * dy)) * (state.Terrain[straight[from]] + state.Terrain[straight[to]]) / 2.0;
            if (state.Relief) extra += Math.Max(0, ClimbOf(state, around, 0, around.Count - 1) - ClimbOf(state, straight, from, to)) * state.AltWeight / state.Base;
            i = to;
        }
        int off = 0, water = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            int c = cells[i];
            if (state.Kind[c] is 0 or Fenced && !state.Net[c] && !state.Water[c]) off++;
            if (i > 0 && i < cells.Count - 1 && state.Wade[c]) water++;
        }
        state.BendsMade++;
        var steps = new byte[cells.Count - 1];
        for (int i = 0; i < steps.Length; i++) steps[i] = StepCode(cells[i], cells[i + 1], state.W);
        return new BentLine { From = cells[0], To = cells[^1], Steps = steps, Extra = extra * state.Base, OffNet = off, Water = water };
    }

    private static byte StepCode(int from, int to, int w) => (byte)((to / w - from / w + 1) * 3 + to % w - from % w + 1);

    internal static int StepOf(byte code, int w) => (code / 3 - 1) * w + code % 3 - 1;

    private static bool AnyFenced(StreetRouteState state, List<int> cells)
    {
        foreach (int c in cells) if (state.Kind[c] == Fenced) return true;
        return false;
    }

    /// <summary>Metros subidos de <paramref name="from"/> a <paramref name="to"/> na lista, mais os descidos, sobre dois: entre as mesmas pontas a
    /// diferença entre dois caminhos é a mesma na ida e na volta (#308).</summary>
    private static double ClimbOf(StreetRouteState state, List<int> cells, int from, int to)
    {
        double sum = 0;
        for (int i = from + 1; i <= to; i++) sum += Math.Abs(state.Alt[cells[i]] - state.Alt[cells[i - 1]]);
        return sum / 2;
    }

    /// <summary>O contorno de um trecho (<see cref="Skirt"/>), guardado com as voltas: quem sai pela mesma quina para lugares diferentes cruza o mesmo
    /// quintal entre as mesmas duas células, e 85% das buscas da cidade eram repetidas. Os passos de todos ficam num vetor só.</summary>
    private static double SkirtOf(StreetRouteState state, int from, int to, List<int> cells)
    {
        long key = ((long)from << 32) | (uint)to;
        if (state.Skirts.TryGetValue(key, out var known))
        {
            cells.Clear();
            cells.Add(from);
            for (int i = 0, at = from; i < known.Count; i++) cells.Add(at += StepOf(state.SkirtSteps[known.At + i], state.W));
            return known.Length;
        }

        double length = Skirt(state, from, to, cells);
        state.SkirtsMade++;
        state.Skirts[key] = (state.SkirtSteps.Count, cells.Count - 1, length);
        for (int i = 1; i < cells.Count; i++) state.SkirtSteps.Add(StepCode(cells[i - 1], cells[i], state.W));
        state.BendSize += SkirtOverhead + cells.Count / 4;
        return length;
    }

    /// <summary>O caminho a pé mais curto entre duas células que rodeia casas e quintais (A* de oito vizinhos, sem cortar a quina da cerca), preferindo o
    /// chão pisado; empate pela célula. Sempre há um: o que está fechado custa muito, não é proibido.</summary>
    private static double Skirt(StreetRouteState state, int from, int to, List<int> cells)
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
        double wade = 1 + Math.Max(3, state.FordPerCell / state.Base); // o vau pesa o que a rota cobra por ele
        double climb = state.Relief ? state.AltWeight / state.Base / 2 : 0; // #308: a volta sobe o menos que pode; sobe e desce pesam igual, a ida e a volta são o mesmo caminho
        var (kind, water, factor, seen, cost, prev, alt) = (state.Kind, state.Wade, state.Factor, state.Seen, state.G, state.Prev, state.Alt);
        double Weight(int c) => kind[c] switch { 0 => water[c] ? wade : factor[c], 1 => SolidStep, 2 => GluedStep, _ => FencedStep };
        int size = 0;
        seen[from] = stamp; cost[from] = 0; prev[from] = -1;
        Push(state, ref size, Left(fx, fy), from);
        while (size > 0)
        {
            double f = state.HeapKey[0];
            int at = Pop(state, ref size);
            if (at == to) break;
            int x = at % w, y = at / w;
            double g = cost[at];
            if (f > g + Left(x, y) + 1e-9) continue;
            double here = Weight(at);
            bool inside = kind[at] == Fenced;
            foreach (var (dx, dy, len) in Steps)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < x0 || ny < y0 || nx > x1 || ny > y1) continue;
                int n = ny * w + nx;
                if (dx != 0 && dy != 0 && (kind[at + dx] != 0 || kind[n - dx] != 0)) continue;
                double c = g + len * (here + Weight(n)) * 0.5 + (climb > 0 ? Math.Abs(alt[n] - alt[at]) * climb : 0);
                if (seen[n] == stamp && c >= cost[n]) continue;
                if ((inside || kind[n] == Fenced) && Pulled(state, at, n)) // #684: por dentro do quintal, só se não há outro jeito, e aí pelo portão
                {
                    c += FencedStep;
                    if (seen[n] == stamp && c >= cost[n]) continue;
                }

                seen[n] = stamp; cost[n] = c; prev[n] = at;
                Push(state, ref size, c + Left(nx, ny), n);
            }
        }
        cells.Clear();
        double length = 0;
        for (int c = to; c >= 0; c = prev[c])
        {
            if (cells.Count > 0) length += cells[^1] % w != c % w && cells[^1] / w != c / w ? Math.Sqrt(2) : 1;
            cells.Add(c);
        }
        cells.Reverse();
        return length;
    }

    /// <summary>As células por onde a pessoa anda a reta: a volta, se ela cruza quintal; senão o passo em diagonal (#660). O passo que corta a quina de
    /// um quintal que a reta só ladeia segue a escada dela, que não a toca.</summary>
    private static void YardWalk(StreetRouteState state, int a, int b, List<int> into)
    {
        bool joined = into.Count > 0 && into[^1] == a;
        if (CrossesYard(state, a, b)) { LineCells(state, a, b, into, skipFirst: joined, all: true); return; }
        int start = into.Count;
        WalkCells(state, state.W, a, b, into);
        if (state.YardOwner.Count == 0) return;
        for (int i = start; i < into.Count; i++)
        {
            if (state.Kind[into[i]] != Fenced) continue;
            into.RemoveRange(start, into.Count - start);
            StraightCells(state, a, b, into, skipFirst: joined, all: true);
            return;
        }
    }

    /// <summary>A reta entre duas células cruza um quintal cercado.</summary>
    private static bool CrossesYard(StreetRouteState state, int a, int b) => state.YardOwner.Count > 0 && Line(state, a, b).Yard;
}
