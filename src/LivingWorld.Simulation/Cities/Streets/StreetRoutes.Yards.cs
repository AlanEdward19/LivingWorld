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

/// <summary>Uma célula da janela em que se procura a volta (<c>Skirt</c>): o chão dela e o caminho até ela.</summary>
internal struct SkirtNode
{
    public double Cost, Weight;
    public float Alt;
    public int Prev, Stamp;
    public byte Kind;
}

/// <summary>Uma das duas pontas da busca da volta: o que ela sabe de cada célula da janela e as células em aberto (a de menor custo primeiro, empate pela célula).</summary>
internal sealed class SkirtSide
{
    public SkirtNode[] Nodes = [];
    public double[] Key = new double[256];
    private int[] _cell = new int[256];
    public int Size;

    public void Push(double key, int cell)
    {
        if (Size == Key.Length)
        {
            Array.Resize(ref Key, Size * 2);
            Array.Resize(ref _cell, Size * 2);
        }
        var (keys, cells) = (Key, _cell);
        int i = Size++;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (!Before(key, cell, keys[parent], cells[parent])) break;
            (keys[i], cells[i]) = (keys[parent], cells[parent]);
            i = parent;
        }
        (keys[i], cells[i]) = (key, cell);
    }

    public int Pop()
    {
        var (keys, cells) = (Key, _cell);
        int top = cells[0], size = --Size;
        double key = keys[size];
        int cell = cells[size], i = 0;
        while (2 * i + 1 is var child && child < size)
        {
            if (child + 1 < size && Before(keys[child + 1], cells[child + 1], keys[child], cells[child])) child++;
            if (!Before(keys[child], cells[child], key, cell)) break;
            (keys[i], cells[i]) = (keys[child], cells[child]);
            i = child;
        }
        (keys[i], cells[i]) = (key, cell);
        return top;
    }

    private static bool Before(double ka, int ca, double kb, int cb) => ka < kb || (ka == kb && ca < cb);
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
    internal const double SolidStep = 40, GluedStep = 12, FencedStep = 400;

    /// <summary>Quanto o contorno pode sair da caixa do trecho, em células: a fileira de casas mais comprida cabe.</summary>
    internal const int BendMargin = 32;

    /// <summary>O prédio dono do quintal cercado em <paramref name="cell"/>; nulo fora de quintal, sem a rua de verdade ou com a regra desligada.</summary>
    internal static long? YardOwnerAt(WorldState world, CellCoord cell)
    {
        if (!world.StreetsOn) return null;
        var state = StateOf(world);
        int i = Index(state, cell);
        return i >= 0 && state.Kind[i] == Fenced ? state.OwnerId[state.YardOwner[i]] : null;
    }

    /// <summary>O carimbo dos prédios de que os quintais e os portões de agora saíram: igual, são os mesmos.</summary>
    internal static ulong YardStampOf(WorldState world) => world.StreetsOn ? StateOf(world).YardStamp : 0;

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
        state.Kind[cell] switch { 0 => 0, Fenced => -state.YardPart[cell], _ => state.Owner[cell] };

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
            cells.AddRange(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(around)[1..]);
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
        return new BentLine { From = cells[0], To = cells[^1], Steps = steps, Extra = extra * state.Base + water * state.FordHours, OffNet = off, Water = water };
    }

    /// <summary>O passo entre duas células que se tocam, num byte. #167 (custo): pela diferença, sem dividir (o mapa tem mais de três colunas).</summary>
    private static byte StepCode(int from, int to, int w)
    {
        int step = to - from, dy = step > 1 ? 1 : step < -1 ? -1 : 0;
        return (byte)((dy + 1) * 3 + step - dy * w + 1);
    }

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

    /// <summary>O caminho a pé mais curto entre duas células que rodeia casas e quintais (oito vizinhos, sem cortar a quina da cerca), preferindo o chão pisado; empate pela
    /// célula. Sempre há um: o que está fechado custa muito, não é proibido. #167 (custo): a busca sai das duas pontas ao mesmo tempo e acaba quando nada em aberto melhora o melhor
    /// encontro. Quem está num beco só abre o beco: de uma ponta só, a volta comprida abria a janela inteira.</summary>
    internal static double Skirt(StreetRouteState state, int from, int to, List<int> cells)
    {
        int w = state.W, h = state.H;
        int fx = from % w, fy = from / w, tx = to % w, ty = to / w;
        int x0 = Math.Max(0, Math.Min(fx, tx) - BendMargin), x1 = Math.Min(w - 1, Math.Max(fx, tx) + BendMargin);
        int y0 = Math.Max(0, Math.Min(fy, ty) - BendMargin), y1 = Math.Min(h - 1, Math.Max(fy, ty) + BendMargin);
        // a janela da busca é um vetor só dela, com o que se sabe de cada célula junto: os da cidade inteira (um por dado, uma casa por célula do mapa) saíam
        // da memória rápida a cada volta. A ordem das células na janela é a do mapa, então o desempate também
        int bw = x1 - x0 + 1, area = bw * (y1 - y0 + 1);
        SkirtSide ahead = state.SkirtAhead, back = state.SkirtBack;
        if (ahead.Nodes.Length < area || state.SkirtStamp == int.MaxValue) (ahead.Nodes, back.Nodes, state.SkirtStamp) = (new SkirtNode[area * 3 / 2], new SkirtNode[area * 3 / 2], 0);
        int stamp = ++state.SkirtStamp;
        double unit = state.LeastFactor;
        double wade = 1 + Math.Max(3, state.FordPerCell / state.Base); // o vau pesa o que a rota cobra por ele
        double climb = state.Relief ? state.AltWeight / state.Base / 2 : 0; // #308: a volta sobe o menos que pode; sobe e desce pesam igual, a ida e a volta são o mesmo caminho
        int start = (fy - y0) * bw + fx - x0, goal = (ty - y0) * bw + tx - x0;
        ahead.Size = back.Size = 0;
        Open(ahead, start, from, Lean(fx, fy));
        Open(back, goal, to, -Lean(tx, ty));
        double best = double.PositiveInfinity; // o melhor encontro das duas pontas
        int meet = -1;
        while (ahead.Size > 0 && back.Size > 0 && ahead.Key[0] + back.Key[0] < best - 1e-9)
        {
            bool forward = ahead.Size <= back.Size; // a ponta com menos em aberto: a que está num beco o esgota
            var (side, other) = forward ? (ahead, back) : (back, ahead);
            var (nodes, met) = (side.Nodes, other.Nodes);
            double f = side.Key[0], left = other.Key[0];
            int here = side.Pop();
            int x = here % bw + x0, y = here / bw + y0, at = y * w + x;
            var node = nodes[here];
            double g = node.Cost;
            if (f > g + (forward ? Lean(x, y) : -Lean(x, y)) + 1e-9) continue;
            bool inside = node.Kind == Fenced, border = x == x0 || x == x1 || y == y0 || y == y1;
            int closed = 0; // dos quatro lados (na ordem de Steps), os que não são chão livre: a diagonal entre eles não passa
            for (int i = 0; i < 8; i++)
            {
                ref readonly var step = ref Steps[i];
                int dx = step.Dx, dy = step.Dy;
                if (border && (x + dx < x0 || y + dy < y0 || x + dx > x1 || y + dy > y1)) continue;
                if (i >= 4 && (closed & ((dx > 0 ? 1 : 2) | (dy > 0 ? 4 : 8))) != 0) continue;
                int next = here + dy * bw + dx;
                ref var there = ref NodeAt(state, nodes, next, at + dy * w + dx, stamp, wade);
                if (i < 4 && there.Kind != 0) closed |= 1 << i;
                if (there.Cost <= g) continue; // já se chegou lá por menos do que custa estar aqui: nem se pesa o passo
                double c = g + step.Len * (node.Weight + there.Weight) * 0.5 + (climb > 0 ? Math.Abs(there.Alt - node.Alt) * climb : 0);
                if (c >= there.Cost) continue;
                if ((inside || there.Kind == Fenced) && Pulled(state, at, at + dy * w + dx)) // #684: por dentro do quintal, só se não há outro jeito, e aí pelo portão
                {
                    c += FencedStep;
                    if (c >= there.Cost) continue;
                }

                (there.Cost, there.Prev) = (c, here);
                ref readonly var across = ref met[next];
                if (across.Stamp == stamp && c + across.Cost < best) (best, meet) = (c + across.Cost, next);
                double key = c + (forward ? Lean(x + dx, y + dy) : -Lean(x + dx, y + dy));
                if (key + left < best) side.Push(key, next); // por ali já não se chega por menos que o melhor encontro
            }
        }

        cells.Clear();
        for (int l = meet; l >= 0; l = ahead.Nodes[l].Prev) cells.Add(CellOf(l));
        cells.Reverse();
        for (int l = back.Nodes[meet].Prev; l >= 0; l = back.Nodes[l].Prev) cells.Add(CellOf(l));
        double length = 0;
        for (int i = 1; i < cells.Count; i++) length += StepCode(cells[i - 1], cells[i], w) % 2 == 1 ? 1 : Math.Sqrt(2);
        return length;

        int CellOf(int local) => (local / bw + y0) * w + local % bw + x0;

        void Open(SkirtSide side, int local, int cell, double key)
        {
            ref var first = ref NodeAt(state, side.Nodes, local, cell, stamp, wade);
            (first.Cost, first.Prev) = (0, -1);
            side.Push(key, local);
        }

        // o que falta até o fim menos o que se andou desde o começo, pela metade: a mesma conta para as duas pontas, com o sinal trocado, e o encontro das buscas sai certo
        double Lean(int x, int y) => (SkirtLeft(x - tx, y - ty, unit) - SkirtLeft(x - fx, y - fy, unit)) / 2;
    }

    /// <summary>A célula na janela da busca, com o que o mapa diz dela lido na primeira vez que a busca a olha.</summary>
    private static ref SkirtNode NodeAt(StreetRouteState state, SkirtNode[] nodes, int local, int cell, int stamp, double wade)
    {
        ref var node = ref nodes[local];
        if (node.Stamp == stamp) return ref node;
        byte kind = state.Kind[cell];
        if (state.AnyDeep && kind == 0 && state.Deep[cell]) kind = 1; // #184: a volta do quintal não entra na água funda
        node.Stamp = stamp;
        node.Kind = kind;
        node.Cost = double.PositiveInfinity;
        node.Weight = kind switch { 0 => state.Wade[cell] ? wade : state.Factor[cell], 1 => SolidStep, 2 => GluedStep, _ => FencedStep };
        if (state.Relief) node.Alt = state.Alt[cell];
        return ref node;
    }

    /// <summary>O mínimo que falta: a distância de oito vizinhos no chão mais barato.</summary>
    private static double SkirtLeft(int dx, int dy, double unit)
    {
        (dx, dy) = (Math.Abs(dx), Math.Abs(dy));
        return unit * (Math.Max(dx, dy) + 0.41421356237309515 * Math.Min(dx, dy));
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
