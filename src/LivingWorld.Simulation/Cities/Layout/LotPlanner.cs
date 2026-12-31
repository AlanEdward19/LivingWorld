using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;

namespace LivingWorld.Simulation.Cities.Layout;

/// <summary>O chão de uma cidade para a colocação (AD-173): plantas, passagens (da porta até a rua) e quintais já
/// tomados. Só cresce dentro de um passe ascendente por Id; derivado, nunca persistido.</summary>
internal sealed class CityGround
{
    public HashSet<CellCoord> Occupied { get; } = [];
    public HashSet<CellCoord> Passages { get; } = [];
    public HashSet<CellCoord> Crofts { get; } = [];

    /// <summary>#659 (AD-421): a faixa da frente e do fundo de cada prédio (<see cref="CityLayoutRules.RowGapCells"/>): nenhum outro prédio
    /// cai ali (rua de verdade e quintal entre as fileiras, não beco).</summary>
    public HashSet<CellCoord> Clearance { get; } = [];

    /// <summary>Falso: não junta as faixas de <see cref="Clearance"/>. Só o lote novo as respeita, e a conta das cercas (<see cref="YardMap"/>) não põe lote.</summary>
    public bool KeepsClearance { get; init; } = true;

    /// <summary>#194: as células de poço, que o caminho da porta até a rua contorna.</summary>
    public IReadOnlyList<CellCoord> Wells { get; init; } = [];

    /// <summary>AD-192 (08d 166, 182): onde o lote novo não pode cair nem dar a porta (o caminho pisado, o chão de outra cidade); nulo
    /// no chão de sempre. Só no chão da busca de quem grava a posição, nunca no plano das posições derivadas.</summary>
    public LotBar? Bar { get; private init; }

    /// <summary>AD-192: o mesmo chão (sem cópia) com o que barra o lote novo.</summary>
    public CityGround WithBar(LotBar bar) => new(this) { Bar = bar };

    private readonly CityGround? _source;
    private LotGrid? _grid;

    /// <summary>#194: o mesmo chão com mais estas células tomadas (os poços); copia só as plantas, e a grade dele é própria.</summary>
    public CityGround WithOccupied(IEnumerable<CellCoord> taken)
    {
        var occupied = new HashSet<CellCoord>(Occupied);
        occupied.UnionWith(taken);
        return new(this, occupied) { Bar = Bar };
    }

    public CityGround() { }

    private CityGround(CityGround source)
    {
        Occupied = source.Occupied;
        Passages = source.Passages;
        Crofts = source.Crofts;
        Clearance = source.Clearance;
        _source = source._source ?? source;
    }

    private CityGround(CityGround source, HashSet<CellCoord> occupied)
    {
        Occupied = occupied;
        Passages = source.Passages;
        Crofts = source.Crofts;
        Clearance = source.Clearance;
    }

    /// <summary>#525: o chão em grade densa, montado na primeira busca de lote e mantido por <see cref="Add"/>. Quem barra
    /// (<see cref="WithBar"/>) lê a do chão de origem.</summary>
    public LotGrid GridFor(StreetNetwork network, WorldMap map)
    {
        if (_source is not null) return _source.GridFor(network, map);
        if (_grid is null || !ReferenceEquals(_grid.Network, network) || !ReferenceEquals(_grid.Map, map))
            _grid = new LotGrid(this, network, map);
        return _grid;
    }

    private void Take(HashSet<CellCoord> set, IReadOnlyList<CellCoord> cells, byte flag, CellCoord origin = default)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = new CellCoord(cells[i].X + origin.X, cells[i].Y + origin.Y);
            set.Add(cell);
            _grid?.Mark(cell, flag);
        }
    }

    /// <summary>Planta, passagem e quintal de um prédio já posicionado. A passagem é a reta da porta até a rua; sem rua à
    /// frente, o caminho mais curto (até <see cref="CityLayoutRules.PathCells"/> passos) da soleira até a rua; sem nenhum, só
    /// a soleira fica livre.</summary>
    public void Add(IReadOnlyList<FootprintCell> footprint, CellCoord origin, int croftCells, StreetNetwork network, WorldMap map, CityLayoutRules rules)
    {
        if (_source is not null) throw new InvalidOperationException("o chão que barra só lê: acrescente no de origem");
        var cut = LotCut.Of(footprint);
        Take(Occupied, cut.Cells, LotGrid.Occupied, origin);
        if (network.Count == 0) return;

        var (door, facing) = (cut.Door, cut.Facing);
        if (KeepsClearance) Take(Clearance, cut.Rows(rules.EffectiveRowGap()), LotGrid.Clearance, origin);
        var back = cut.Croft(croftCells);
        var croft = back.Length == 0 ? [] : new List<CellCoord>(back.Length);
        foreach (var b in back)
        {
            var abs = new CellCoord(b.X + origin.X, b.Y + origin.Y);
            if (!network.Contains(abs) && abs.X >= 0 && abs.Y >= 0 && abs.X < map.Width && abs.Y < map.Height) croft.Add(abs);
        }

        var run = new List<CellCoord>();
        bool reached = false;
        for (int j = 1; j <= rules.MaxFrontYardCells() + 1; j++)
        {
            var cell = new CellCoord(origin.X + door.X + facing.X * j, origin.Y + door.Y + facing.Y * j);
            if (network.Contains(cell)) { reached = true; break; }
            run.Add(cell);
        }
        if (reached) Take(Passages, run, LotGrid.Passage);
        else if (LotPlanner.PathToStreet(this, network, map, run[0], rules.PathCells, [.. croft, .. Wells]) is { } path) Take(Passages, path, LotGrid.Passage);
        else Take(Passages, [run[0]], LotGrid.Passage); // sem rua nem caminho, ao menos a soleira fica livre

        Take(Crofts, croft, LotGrid.Croft);
    }
}

/// <summary>AD-192 (08d 166, 182): o que barra o lote novo, lido na hora (sem copiar células): o chão pisado (trilha ou mais) e os
/// limites das outras cidades.</summary>
internal sealed class LotBar(LivingWorld.Simulation.Cities.Streets.GroundLedger? trodden, LivingWorld.Domain.Cities.Spatial.CityBounds[] neighbours,
    LivingWorld.Domain.Cities.Spatial.CityBounds? reach = null, LivingWorld.Simulation.Economy.Mining.MineLedger? mines = null,
    Func<CellCoord, bool>? across = null)
{
    public bool InNeighbour(CellCoord cell)
    {
        foreach (var box in neighbours)
            if (box.Contains(cell)) return true;
        return false;
    }

    public bool Covers(CellCoord cell) =>
        (trodden is not null && trodden.SurfaceAt(cell) != LivingWorld.Simulation.Cities.Streets.GroundSurface.None) || InNeighbour(cell)
        || (reach is { } r && !r.Contains(cell)) || mines?.KeepsClear(cell) == true || across?.Invoke(cell) == true;
}

/// <summary>Quem constrói e o que pode pagar (AD-173). <see cref="Dwelling"/> falso: oficina, mercado, celeiro.</summary>
internal readonly record struct LotProfile(bool Dwelling, bool Crafts, int Members, double MeansPerHead, double MedianMeansPerHead)
{
    public static readonly LotProfile Workshop = new(false, true, 0, 0, 0);

    /// <summary>Casa erguida pela cidade, sem família conhecida ainda: lote de lavrador, sem meios declarados.</summary>
    public static readonly LotProfile UnknownHousehold = new(true, false, 0, 0, 0);
}

/// <summary>O lote que a pessoa escolhe num lugar: quintal da frente, recuo dos vizinhos e quintal de trás.</summary>
internal readonly record struct LotTerms(int FrontYard, int Setback, int Croft)
{
    /// <summary>A escolha (AD-173): oficina abre na rua, sem quintal; pobre ergue casebre encostado, porta na rua; artesão
    /// no centro divide parede e abre na rua; lavrador tem quintal da frente e croft, maior se a família é grande; no centro
    /// (terra cara) só quem tem meios faz quintal.</summary>
    public static LotTerms Choose(CityLayoutRules rules, LotProfile profile, bool central)
    {
        int sidewalk = Math.Clamp(rules.SidewalkCells, 0, rules.MaxFrontYardCells()); // #258: a calçada entre a porta e a rua, o que o cenário declara
        if (!profile.Dwelling) return new LotTerms(sidewalk, rules.SideSetbackCells, 0);
        double median = profile.MedianMeansPerHead;
        bool poor = median > 0 && profile.MeansPerHead < median * rules.PoorMeansFraction;
        bool rich = median > 0 && profile.MeansPerHead > median * rules.RichMeansFactor;
        if (poor) return new LotTerms(sidewalk, 0, 0);
        int croft = profile.Crafts
            ? rules.ArtisanCroftCells
            : rules.FarmerCroftCells + (rules.LargeFamilyMembers > 0 && profile.Members >= rules.LargeFamilyMembers ? 1 : 0);
        if (central && !rich) croft = 0;
        int front = Math.Max(sidewalk, profile.Crafts ? 0 : rules.FrontYardCells);
        int setback = central && profile.Crafts && !rich ? 0 : rules.SideSetbackCells;
        return new LotTerms(front, setback, croft);
    }

    /// <summary>Degraus da rua: 0 = o lote escolhido; 1 = sem quintal de trás; 2 = parede-meia, ainda de frente para a rua.</summary>
    public LotTerms AtLevel(int level) => level switch
    {
        0 => this,
        1 => this with { Croft = 0 },
        _ => this with { Croft = 0, Setback = 0 },
    };
}

/// <summary>Busca de lote ao longo das ruas (AD-173): percorre as células de rua em ordem de profundidade (a vila cresce do
/// largo para fora) e, para cada uma, a origem que põe a porta da planta de frente para ela, com o quintal da frente
/// escolhido. Determinística; <paramref name="start"/>/<c>found</c> são o índice do candidato, para os marcos do passe.</summary>
internal static class LotPlanner
{
    /// <summary>Uma planta possível do prédio (orientação e células). Quem constrói escolhe a orientação que põe a porta para
    /// a rua; prédio derivado (sem posição gravada) só tem a orientação que a identidade dá.</summary>
    public readonly record struct Option(int Orientation, IReadOnlyList<FootprintCell> Footprint);

    public static (CellCoord Origin, int Croft, int Orientation)? Find(
        CityGround ground, StreetNetwork network, WorldMap map, CityLayoutRules rules, IReadOnlyList<Option> options,
        LotProfile profile, int level, int start, out int found, int[]? order = null) =>
        Find(ground, network, map, rules, options, profile, level, start, out found, out _, order);

    /// <summary><paramref name="firm"/> (#525): o primeiro candidato que não falhou para sempre (o achado, ou antes dele um que só o que
    /// barra recusou, e o que barra muda). Todo índice menor falhou no terreno ou no chão, que só cresce: vale como marco.</summary>
    public static (CellCoord Origin, int Croft, int Orientation)? Find(
        CityGround ground, StreetNetwork network, WorldMap map, CityLayoutRules rules, IReadOnlyList<Option> options,
        LotProfile profile, int level, int start, out int found, out int firm, int[]? order = null)
    {
        firm = int.MaxValue;
        var grid = ground.GridFor(network, map);
        int perCell = rules.MaxFrontYardCells() + 1;
        int perStreet = perCell * options.Count;
        order ??= profile.Dwelling ? network.Nearest : network.MainFirst; // AD-184: quem escolhe pode olhar a partir de outro lugar
        int total = network.Count * perStreet;
        var central = LotTerms.Choose(rules, profile, central: true).AtLevel(level);
        var outer = LotTerms.Choose(rules, profile, central: false).AtLevel(level);
        var shapes = new LotShape?[options.Count * 2];
        for (int i = Math.Max(0, start); i < total; i++)
        {
            int streetIndex = order[i / perStreet];
            int option = i % perStreet / perCell;
            bool isCentral = network.Depth[streetIndex] <= rules.CentralDepthCells;
            var terms = isCentral ? central : outer;
            int k = perCell - i % perCell; // passos da porta até a rua: o quintal da frente primeiro
            if (k > terms.FrontYard + 1) continue;
            ref var slot = ref shapes[option * 2 + (isCentral ? 0 : 1)];
            var shape = slot ??= LotShape.Of(options[option].Footprint, terms.Setback, terms.Croft, rules.EffectiveRowGap());
            var street = network.Cells[streetIndex];
            if (ground.Bar is { } bar && bar.InNeighbour(street)) // AD-192: o traçado cortado no chão da vizinha
            {
                firm = Math.Min(firm, i);
                continue;
            }
            var origin = new CellCoord(street.X - shape.Facing.X * k - shape.Door.X, street.Y - shape.Facing.Y * k - shape.Door.Y);
            var fit = FitOf(grid, ground.Bar, shape, origin, k, level);
            if (fit == Fit.Never) continue;
            firm = Math.Min(firm, i);
            if (fit == Fit.Barred) continue;
            found = i;
            return (origin, terms.Croft, options[option].Orientation);
        }
        found = total;
        firm = Math.Min(firm, total);
        return null;
    }

    /// <summary>Caminho a pé (AD-173) da soleira <paramref name="doorstep"/> até a primeira célula de rua, por terra seca livre
    /// (sem planta, quintal nem passagem de outro prédio, nem <paramref name="own"/>), em até <paramref name="maxSteps"/> células;
    /// as células do caminho, sem a rua. Busca em largura com vizinhos em ordem fixa: determinístico. O chão só cresce, então
    /// um lote sem caminho continua sem caminho (os marcos do passe valem).</summary>
    public static List<CellCoord>? PathToStreet(
        CityGround ground, StreetNetwork network, WorldMap map, CellCoord doorstep, int maxSteps, HashSet<CellCoord> own)
    {
        var grid = ground.GridFor(network, map);
        if (!Free(grid, doorstep, own)) return null;
        if (network.Contains(doorstep)) return [];
        if (maxSteps <= 0) return null;
        var parent = new Dictionary<CellCoord, CellCoord> { [doorstep] = doorstep };
        var frontier = new List<CellCoord> { doorstep };
        for (int step = 0; step < maxSteps && frontier.Count > 0; step++)
        {
            var next = new List<CellCoord>();
            foreach (var cell in frontier)
                foreach (var n in (ReadOnlySpan<CellCoord>)[new(cell.X, cell.Y + 1), new(cell.X + 1, cell.Y), new(cell.X, cell.Y - 1), new(cell.X - 1, cell.Y)])
                {
                    if (parent.ContainsKey(n)) continue;
                    if (network.Contains(n))
                    {
                        var path = new List<CellCoord>();
                        for (var at = cell; ; at = parent[at])
                        {
                            path.Add(at);
                            if (at == doorstep) break;
                        }
                        path.Reverse();
                        return path;
                    }
                    if (!Free(grid, n, own)) continue;
                    parent[n] = cell;
                    next.Add(n);
                }
            frontier = next;
        }
        return null;
    }

    private static bool Free(LotGrid grid, CellCoord cell, HashSet<CellCoord> own) =>
        (grid.At(cell.X, cell.Y) & ~(LotGrid.Street | LotGrid.Clearance)) == 0 && !own.Contains(cell);

    /// <summary>Lote fora da frente de rua (AD-173): a casa mais perto do largo cuja soleira chega à rua por um caminho a pé
    /// curto. Varre as células em volta do largo por distância; mesmo índice de candidato para os marcos (<paramref name="firm"/>, ver
    /// <see cref="Find"/>). <paramref name="within"/> (#525): só interessa lote a menos dessa distância (Chebyshev) do largo; a varredura
    /// para quando nenhum candidato adiante pode estar mais perto.</summary>
    public static (CellCoord Origin, int Croft, int Orientation)? FindViaPath(
        CityGround ground, StreetNetwork network, WorldMap map, CityLayoutRules rules, IReadOnlyList<Option> options,
        LotProfile profile, int level, int start, out int found) =>
        FindViaPath(ground, network, map, rules, options, profile, level, start, int.MaxValue, out found, out _);

    public static (CellCoord Origin, int Croft, int Orientation)? FindViaPath(
        CityGround ground, StreetNetwork network, WorldMap map, CityLayoutRules rules, IReadOnlyList<Option> options,
        LotProfile profile, int level, int start, int within, out int found, out int firm)
    {
        firm = int.MaxValue;
        var grid = ground.GridFor(network, map);
        // em linha reta, quem está a até d (Chebyshev) do largo está a no máximo d·√2; a ordem de Around é a distância em linha reta
        long farthestSq = within == int.MaxValue ? long.MaxValue : 2L * Math.Max(0, within - 1) * Math.Max(0, within - 1);
        var around = network.Around;
        int total = around.Length * options.Count;
        var central = LotTerms.Choose(rules, profile, central: true).AtLevel(level);
        var outer = LotTerms.Choose(rules, profile, central: false).AtLevel(level);
        var shapes = new LotShape?[options.Count * 2];
        int centralSq = rules.CentralDepthCells * rules.CentralDepthCells;
        for (int i = Math.Max(0, start); i < total; i++)
        {
            int option = i % options.Count;
            var origin = around[i / options.Count];
            long dx = origin.X - network.Center.X, dy = origin.Y - network.Center.Y;
            if (dx * dx + dy * dy > farthestSq)
            {
                found = i;
                firm = Math.Min(firm, i);
                return null;
            }
            bool isCentral = dx * dx + dy * dy <= centralSq;
            var terms = isCentral ? central : outer;
            ref var slot = ref shapes[option * 2 + (isCentral ? 0 : 1)];
            var shape = slot ??= LotShape.Of(options[option].Footprint, terms.Setback, terms.Croft, rules.EffectiveRowGap());
            var fit = FitOf(grid, ground.Bar, shape, origin, 1, level);
            if (fit == Fit.Never) continue;
            if (fit == Fit.Barred)
            {
                firm = Math.Min(firm, i);
                continue;
            }
            var doorstep = new CellCoord(origin.X + shape.Door.X + shape.Facing.X, origin.Y + shape.Door.Y + shape.Facing.Y);
            var own = new HashSet<CellCoord>();
            foreach (var c in shape.Cells) own.Add(new CellCoord(c.X + origin.X, c.Y + origin.Y));
            foreach (var c in shape.Croft) own.Add(new CellCoord(c.X + origin.X, c.Y + origin.Y));
            if (PathToStreet(ground, network, map, doorstep, rules.PathCells, own) is not { } path) continue;
            if (rules.PathLotsKeepFrontYard && path.Count < terms.FrontYard) continue; // #468: a porta não cola na rua nem cobre a calçada
            found = i;
            firm = Math.Min(firm, i);
            return (origin, terms.Croft, options[option].Orientation);
        }
        found = total;
        firm = Math.Min(firm, total);
        return null;
    }

    /// <summary>Profundidade (passos de rua desde o largo) do candidato de índice <paramref name="found"/>.</summary>
    public static int DepthOf(StreetNetwork network, CityLayoutRules rules, int optionCount, LotProfile profile, int found)
    {
        int perStreet = (rules.MaxFrontYardCells() + 1) * optionCount;
        int street = (profile.Dwelling ? network.Nearest : network.MainFirst)[found / perStreet];
        return network.Depth[street];
    }

    /// <summary>Cabe; não cabe nem caberá (terreno ou chão tomado, que só cresce); ou só não cabe pelo que barra agora (<see cref="LotBar"/>).</summary>
    internal enum Fit { Yes, Never, Barred }

    /// <summary>Planta em terra seca, fora de rua, passagem e (até o degrau 1) quintal alheio; recuo livre de plantas; a
    /// passagem da porta até a rua livre; o quintal de trás livre. O que barra o lote novo é visto por último.</summary>
    private static Fit FitOf(LotGrid grid, LotBar? barred, LotShape shape, CellCoord origin, int k, int level)
    {
        int taken = LotGrid.Outside | LotGrid.Wet | LotGrid.Street | LotGrid.Occupied | LotGrid.Passage
            | (level < 2 ? LotGrid.Croft | LotGrid.Clearance : 0); // #659: nem na frente ou no fundo de outro prédio (até o degrau 1)
        foreach (var c in shape.Cells)
            if ((grid.At(c.X + origin.X, c.Y + origin.Y) & taken) != 0) return Fit.Never;
        foreach (var c in shape.Halo)
            if ((grid.At(c.X + origin.X, c.Y + origin.Y) & LotGrid.Occupied) != 0) return Fit.Never;
        if (level < 2) // #659: a frente e o fundo deste ficam livres de prédio; no degrau 2 (falta terra) fundo com fundo, como o casebre
            foreach (var c in shape.Rows)
                if ((grid.At(c.X + origin.X, c.Y + origin.Y) & LotGrid.Occupied) != 0) return Fit.Never;
        // Passagem e quintal podem ter água (vau, poça, regato no fundo); só a casa pede chão seco.
        for (int j = 1; j < k; j++)
            if ((grid.At(origin.X + shape.Door.X + shape.Facing.X * j, origin.Y + shape.Door.Y + shape.Facing.Y * j)
                & (LotGrid.Outside | LotGrid.Street | LotGrid.Occupied | LotGrid.Croft)) != 0) return Fit.Never;
        foreach (var c in shape.Croft)
            if ((grid.At(c.X + origin.X, c.Y + origin.Y)
                & (LotGrid.Outside | LotGrid.Street | LotGrid.Occupied | LotGrid.Passage)) != 0) return Fit.Never;
        if (barred is null) return Fit.Yes;
        foreach (var c in shape.Cells)
            if (barred.Covers(new CellCoord(c.X + origin.X, c.Y + origin.Y))) return Fit.Barred;
        foreach (var c in shape.Croft)
            if (barred.Covers(new CellCoord(c.X + origin.X, c.Y + origin.Y))) return Fit.Barred;
        return Fit.Yes;
    }

    /// <summary>Identidade da busca para os marcos: planta, porta, degrau e os termos do lote (no centro e fora dele).</summary>
    public static ulong Key(IReadOnlyList<Option> options, CityLayoutRules rules, LotProfile profile, int level)
    {
        ulong hash = 0xCBF29CE484222325UL ^ (ulong)(level + 101);
        foreach (var c in options.SelectMany(o => o.Footprint))
        {
            hash = (hash ^ (uint)c.Cell.X) * 1099511628211UL;
            hash = (hash ^ (uint)c.Cell.Y) * 1099511628211UL;
            hash = (hash ^ (uint)c.Material) * 1099511628211UL;
        }
        foreach (bool central in new[] { true, false })
        {
            var t = LotTerms.Choose(rules, profile, central).AtLevel(level);
            hash = (hash ^ (uint)(t.FrontYard * 1000 + t.Setback * 100 + t.Croft)) * 1099511628211UL;
        }
        return (hash ^ (profile.Dwelling ? 7UL : 13UL)) * 1099511628211UL;
    }
}
