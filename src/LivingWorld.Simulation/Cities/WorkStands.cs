using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Simulation.Cities;

/// <summary>#223: onde cada trabalhador fica enquanto trabalha, pelo ofício e pelo lugar (nada de pilha no mesmo ladrilho). Quem
/// trabalha na lavoura fica nas células de cultivo em volta do prédio da fazenda (o campo, fora da planta); nos outros ofícios, nas
/// células de piso do térreo e, quando enchem, nas do chão em volta. Cada célula comporta <see cref="LivingWorld.Domain.Population.PlayerRules.CellCrowd"/> pessoas;
/// a escolha é a célula menos cheia (a mais perto no empate) e só depende da ordem dos NPCs, sem RNG. Só lê o mundo, nunca guarda.
/// #253: na lavoura cada lavrador tem um canteiro (<see cref="LivingWorld.Domain.Population.PlayerRules.FieldPlotCells"/> de lado, um por canteiro),
/// num reticulado alinhado à planta e até <see cref="MaxFieldRing"/> anéis: a turma fica espalhada pelo campo, a metros uma da outra, não num bloco.
/// AD-291: a lavoura grande é vários campos (<see cref="LivingWorld.Domain.Population.PlayerRules.FieldCrew"/> lavradores cada), com uma faixa da
/// mesma largura entre dois campos (pousio, sebe, caminho); um campo enche antes do próximo, e a turma de cada campo trabalha junta.
/// #674 (AD-428): o quintal cercado e o caminho da porta das casas não são campo nem chão de ofício, e só é campo o chão a que se chega da porta
/// da lavoura sem pular cerca nem atravessar casa.</summary>
internal static class WorkStands
{
    /// <summary>Até onde, em células a partir da planta, o campo e o chão em volta alcançam.</summary>
    internal const int MaxRing = 8;

    /// <summary>#253: até onde vai o campo quando cada lavrador tem o seu canteiro (a lavoura de uma turma é grande). AD-291: com os campos
    /// separados por faixas da mesma largura, só um quarto do chão tem canteiro: o alcance dobra (72 m).</summary>
    internal const int MaxFieldRing = 48;

    /// <summary>Quantas pessoas cabem num posto do lugar: um por canteiro na lavoura com canteiro; a lotação da célula nos outros.</summary>
    internal static int LimitOf(WorldState world, Workplace workplace) =>
        IsField(workplace) && world.Players.FieldPlotCells > 1 ? 1 : Math.Max(1, world.Players.CellCrowd);

    /// <summary>A lavoura (o ofício que cultiva): a oficina do tipo fazenda.</summary>
    internal static bool IsField(Workplace workplace) => workplace.LocationType.Id == CropSystem.DefaultFarmLocationTypeId;

    /// <summary>Derivado e descartável: vale enquanto o conjunto de prédios do mundo não muda (nunca persistido nem lido pelo hash).</summary>
    private sealed class Derived(long version, int buildings, int shafts)
    {
        public long Version { get; } = version;
        public int Buildings { get; } = buildings;
        public int Shafts { get; } = shafts; // #308: o poço novo toma chão
        public Taken? Blocked { get; set; }
        public Dictionary<(long Building, int Wanted), CellCoord[]> Stands { get; } = [];
        public Dictionary<CellCoord, CellCoord[]> Mouths { get; } = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldState, Derived> Cache = new();

    private static Derived DerivedOf(WorldState world)
    {
        long version = Building.LayoutVersion;
        if (Cache.TryGetValue(world, out var known) && known.Version == version && known.Buildings == world.Buildings.Count
            && known.Shafts == (world.Mines?.Shafts ?? 0)) return known;
        var fresh = new Derived(version, world.Buildings.Count, world.Mines?.Shafts ?? 0);
        Cache.AddOrUpdate(world, fresh);
        return fresh;
    }

    /// <summary>Postos do prédio (<see cref="Of"/>), guardados enquanto o conjunto de prédios não muda; a lotação pedida entra por
    /// faixas de 8 pessoas, para a lista não mudar a cada contratação.</summary>
    internal static CellCoord[] StandsOf(WorldState world, Building building, Workplace workplace)
    {
        if (world.Mines?.Of(workplace.Id.Value)?.OpenShaft is { } shaft && MouthStands(world, workplace, shaft) is { Length: > 0 } atMine) return atMine; // #308: a turma trabalha na boca da mina
        var derived = DerivedOf(world);
        int wanted = (workplace.Employees.Count + 7) / 8 * 8;
        if (derived.Stands.TryGetValue((building.Id.Value, wanted), out var known)) return known;
        derived.Blocked ??= BlockedCells(world);
        return derived.Stands[(building.Id.Value, wanted)] = Of(world, building, workplace, derived.Blocked, wanted);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldState, Dictionary<(long Building, CellCoord Local), LivingWorld.Domain.Population.InteriorOccupancy>> Posts = new();

    /// <summary>#1338 (custo): o registro de quem está neste posto, um por posto: a turma do pátio troca de posto entre si todo dia, e cada chegada
    /// criava um igual ao de ontem. O registro é imutável e diz só o próprio lugar: obra nenhuma o envelhece.</summary>
    internal static LivingWorld.Domain.Population.InteriorOccupancy PostAt(WorldState world, BuildingId building, CellCoord local)
    {
        var posts = Posts.GetValue(world, static _ => []);
        if (!posts.TryGetValue((building.Value, local), out var post)) posts[(building.Value, local)] = post = new(building, new(0), local);
        return post;
    }

    /// <summary>#308: os postos em volta da boca da mina (fora do poço e do monte de rejeito, e aonde se vai da casa sem passar por eles), do mais
    /// perto ao mais longe; guardados por boca enquanto os prédios e os poços não mudam.</summary>
    private static CellCoord[] MouthStands(WorldState world, Workplace workplace, LivingWorld.Simulation.Economy.Mining.MineCut shaft)
    {
        var derived = DerivedOf(world);
        if (derived.Mouths.TryGetValue(shaft.Cell, out var known)) return known;
        derived.Blocked ??= BlockedCells(world);
        var result = new List<CellCoord>();
        for (int ring = 1; ring <= 3; ring++)
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                    var cell = new CellCoord(shaft.X + dx, shaft.Y + dy);
                    if (derived.Blocked.Contains(cell) || !world.Map.TryGetCell(cell, out var ground) || ground.HasWater) continue;
                    if (LivingWorld.Simulation.Economy.Mining.MineSpoil.ClearWalk(world, workplace, shaft, cell)) result.Add(cell);
                }
        return derived.Mouths[shaft.Cell] = [.. result];
    }

    /// <summary>#308: a célula está sob a planta de um prédio ou no chão tomado por mina e gruta (<see cref="HillGround"/>), pela mesma lista dos postos.</summary>
    internal static bool IsUnderBuilding(WorldState world, CellCoord cell)
    {
        var derived = DerivedOf(world);
        return (derived.Blocked ??= BlockedCells(world)).Contains(cell);
    }

    /// <summary>As de <see cref="BlockedCells"/>, guardadas enquanto o conjunto de prédios não muda (só para ler).</summary>
    internal static Taken KnownBlockedCells(WorldState world) => DerivedOf(world).Blocked ??= BlockedCells(world);


    /// <summary>O chão que já tem dono: o que não se atravessa (planta de prédio, quintal cercado) e o caminho de porta, por onde se passa
    /// mas onde ninguém fica trabalhando.</summary>
    internal sealed record Taken(HashSet<CellCoord> Closed, HashSet<CellCoord> Paths)
    {
        public bool Contains(CellCoord cell) => Closed.Contains(cell) || Paths.Contains(cell);
    }

    /// <summary>Células (mundo) cobertas por planta de prédio, quintal cercado (#674) ou caminho de porta: ali não é campo.</summary>
    internal static Taken BlockedCells(WorldState world)
    {
        var yards = Layout.YardMap.Of(world, long.MaxValue);
        int planted = 0;
        foreach (var building in world.Buildings) if (building.Position is not null) planted += BuildingFootprintGenerator.Generate(building).Count;
        var closed = new HashSet<CellCoord>(planted + yards.Fenced.Count);
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin) continue;
            foreach (var cell in BuildingFootprintGenerator.Generate(building))
                closed.Add(new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y));
        }

        foreach (var cell in yards.Fenced.Keys) closed.Add(cell);
        HillGround.AddTo(world, closed); // #308: a mina e a gruta
        return new Taken(closed, yards.Paths);
    }

    /// <summary>#674: as células a que se chega a pé da soleira da lavoura sem pular cerca nem atravessar casa, até <paramref name="reach"/>
    /// células da caixa da planta (e uma folga para dar a volta); nulo se a soleira está fechada (aí vale o campo inteiro).</summary>
    private static Reach? Walkable(WorldState world, Building building, CellCoord origin, Taken blocked, int minX, int minY, int maxX, int maxY, int reach)
    {
        const int Slack = 8;
        int x0 = minX - reach - Slack, y0 = minY - reach - Slack, w = maxX + reach + Slack - x0 + 1, h = maxY + reach + Slack - y0 + 1;
        var (door, facing) = BuildingLayoutCache.DoorOf(building);
        var start = new CellCoord(origin.X + door.X + facing.X, origin.Y + door.Y + facing.Y);
        if (blocked.Closed.Contains(start) || !world.Map.TryGetCell(start, out _)) return null;
        // a grade e a fila servem a uma lavoura de cada vez: ficam na linha de execução, em vez de um conjunto novo por prédio
        var seen = (_reached ??= new System.Collections.BitArray(w * h));
        if (seen.Length < w * h) seen.Length = w * h;
        seen.SetAll(false);
        var queue = _toReach ??= new Queue<CellCoord>();
        queue.Clear();
        var area = new Reach(seen, x0, y0, w, h);
        Visit(start);
        while (queue.TryDequeue(out var at))
        {
            Visit(new(at.X, at.Y + 1));
            Visit(new(at.X + 1, at.Y));
            Visit(new(at.X, at.Y - 1));
            Visit(new(at.X - 1, at.Y));
        }
        return area;

        void Visit(CellCoord next)
        {
            if (!area.Has(next) || area.Contains(next) || blocked.Closed.Contains(next) || !world.Map.TryGetCell(next, out _)) return;
            seen[(next.Y - y0) * w + next.X - x0] = true;
            queue.Enqueue(next);
        }
    }

    [ThreadStatic] private static System.Collections.BitArray? _reached;
    [ThreadStatic] private static Queue<CellCoord>? _toReach;

    /// <summary>As células alcançadas dentro de uma caixa (<see cref="Walkable"/>); vale até a próxima busca.</summary>
    private readonly record struct Reach(System.Collections.BitArray Seen, int X0, int Y0, int W, int H)
    {
        public bool Has(CellCoord cell) => cell.X >= X0 && cell.X < X0 + W && cell.Y >= Y0 && cell.Y < Y0 + H;
        public bool Contains(CellCoord cell) => Has(cell) && Seen[(cell.Y - Y0) * W + cell.X - X0];
    }

    /// <summary>Postos do prédio em coordenadas do mundo, do mais perto ao mais longe: o campo (lavoura) ou o piso do térreo e depois
    /// o chão em volta. Há células até caber <paramref name="wanted"/> pessoas na lotação, ou até <see cref="MaxRing"/>.</summary>
    internal static CellCoord[] Of(WorldState world, Building building, Workplace workplace, Taken blocked, int wanted)
    {
        if (building.Position is not { } origin) return [];
        int crowd = LimitOf(world, workplace);
        int plot = IsField(workplace) ? world.Players.FieldPlotCells : 1;
        int maxRing = plot > 1 ? MaxFieldRing : MaxRing;
        var footprint = BuildingFootprintGenerator.Generate(building);
        var result = new List<CellCoord>();
        if (!IsField(workplace))
            foreach (var cell in BuildingLayoutCache.Of(building).WalkableByFloor[0])
                result.Add(new CellCoord(origin.X + cell.Cell.X, origin.Y + cell.Cell.Y));

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var cell in footprint)
        {
            int x = origin.X + cell.Cell.X, y = origin.Y + cell.Cell.Y;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }

        var streets = StreetCellsNear(world, building);
        var walkable = plot > 1 && !world.StreetRules.OpenYards ? Walkable(world, building, origin, blocked, minX, minY, maxX, maxY, maxRing) : null;
        var onStreet = new List<CellCoord>();
        var layout = FieldLayoutOf(world, workplace);
        // AD-291: os canteiros de cada campo, na ordem em que o campo aparece (o mais perto primeiro), até a turma do campo
        var fields = layout.Crew > 0 ? new Dictionary<(int, int), List<CellCoord>>() : null;
        var fieldOrder = layout.Crew > 0 ? new List<(int, int)>() : null;
        int plots = 0;
        for (int ring = 1; ring <= maxRing; ring++)
        {
            for (int y = minY - ring; y <= maxY + ring; y++)
                for (int x = minX - ring; x <= maxX + ring; x++)
                {
                    if (x > minX - ring && x < maxX + ring && y > minY - ring && y < maxY + ring) continue; // só o anel
                    if (plot > 1 && (Mod(x - origin.X, plot) != 0 || Mod(y - origin.Y, plot) != 0)) continue; // #253: o reticulado dos canteiros
                    List<CellCoord>? inField = null;
                    (int, int) key = default;
                    if (fields is not null)
                    {
                        if (FieldAt(layout, x - origin.X, y - origin.Y) is not { } at) continue; // AD-291: a faixa entre dois campos
                        key = at;
                        if (fields.TryGetValue(key, out inField) && inField.Count >= layout.Crew) continue; // o campo já tem a turma inteira
                    }
                    var cell = new CellCoord(x, y);
                    if (blocked.Contains(cell) || (walkable is { } reached && !reached.Contains(cell)) || !world.Map.TryGetCell(cell, out var terrain) || terrain.HasWater) continue;
                    if (streets is not null && streets.Contains(cell)) { onStreet.Add(cell); continue; }
                    plots++;
                    if (fields is null) { result.Add(cell); continue; }
                    if (inField is null) { fields[key] = inField = []; fieldOrder!.Add(key); }
                    inField.Add(cell);
                }

            if ((long)plots * crowd >= Math.Max(1, wanted)) break; // ao menos um posto: no reticulado o 1º anel pode não ter canteiro
        }

        if (fields is not null)
            foreach (var key in fieldOrder!) result.AddRange(fields[key]); // um campo enche antes do próximo: a turma do campo trabalha junta
        // rua só como último recurso (ninguém fica no meio da passagem enquanto sobra campo)
        if ((long)plots * crowd < Math.Max(1, wanted)) result.AddRange(onStreet);
        return [.. result];
    }

    /// <summary>AD-291: o desenho dos campos da lavoura: a turma de um campo, o lado do campo em células (canteiros bastantes para a turma,
    /// num quadrado) e o passo entre dois campos (o campo mais a faixa da mesma largura). Sem turma (0), fora da lavoura ou sem canteiro: um campo só.</summary>
    internal readonly record struct FieldLayout(int Crew, int Side, int Pitch);

    internal static FieldLayout FieldLayoutOf(WorldState world, Workplace workplace)
    {
        int plot = IsField(workplace) ? world.Players.FieldPlotCells : 1;
        int crew = world.Players.FieldCrew;
        if (plot <= 1 || crew <= 0) return new FieldLayout(0, 0, 0);
        int perSide = 1;
        while (perSide * perSide < crew) perSide++;
        int side = perSide * plot;
        return new FieldLayout(crew, side, 2 * side);
    }

    /// <summary>AD-291: o campo (coluna, linha) da célula (relativa à origem do prédio); nulo na faixa entre dois campos.</summary>
    internal static (int, int)? FieldAt(FieldLayout layout, int dx, int dy)
    {
        if (layout.Crew <= 0) return (0, 0);
        int fx = FloorDiv(dx, layout.Pitch), fy = FloorDiv(dy, layout.Pitch);
        if (dx - fx * layout.Pitch >= layout.Side || dy - fy * layout.Pitch >= layout.Side) return null;
        return (fx, fy);
    }

    /// <summary>AD-291: o campo em que está um posto da lavoura (em coordenadas do mundo); nulo fora da lavoura ou na faixa entre campos.</summary>
    internal static (int, int)? FieldOf(WorldState world, Building building, Workplace workplace, CellCoord cell) =>
        !IsField(workplace) || building.Position is not { } origin ? null : FieldAt(FieldLayoutOf(world, workplace), cell.X - origin.X, cell.Y - origin.Y);

    private static int FloorDiv(int value, int m)
    {
        int q = value / m;
        return value % m != 0 && value < 0 ? q - 1 : q;
    }

    /// <summary>A célula menos cheia (a mais perto no empate) com vaga na lotação; nula se todas estão cheias.</summary>
    internal static CellCoord? Pick(WorldState world, CellCoord[] stands, Dictionary<CellCoord, int> crowd) =>
        Pick(stands, crowd, Math.Max(1, world.Players.CellCrowd));

    /// <summary>Como o outro, com a lotação do lugar (<see cref="LimitOf"/>).</summary>
    internal static CellCoord? Pick(CellCoord[] stands, Dictionary<CellCoord, int> crowd, int limit)
    {
        CellCoord? best = null;
        int bestCount = int.MaxValue;
        for (int i = 0; i < stands.Length; i++)
        {
            int count = crowd.GetValueOrDefault(stands[i]);
            if (count >= limit || count >= bestCount) continue;
            best = stands[i];
            bestCount = count;
            if (count == 0) break;
        }

        return best;
    }

    /// <summary>#469: a mesma escolha de <see cref="Pick(CellCoord[], Dictionary{CellCoord, int}, int)"/> para quem escolhe vários seguidos
    /// na mesma lista: <paramref name="from"/> é até onde já se sabe que todo posto tem alguém (só vale enquanto a lotação não cai). O
    /// primeiro posto vazio ganha de qualquer outro; sem nenhum vazio, a conta inteira (com um por posto, não há vaga).</summary>
    internal static CellCoord? Pick(CellCoord[] stands, Dictionary<CellCoord, int> crowd, int limit, ref int from)
    {
        for (int i = Math.Max(0, from); i < stands.Length; i++)
            if (crowd.GetValueOrDefault(stands[i]) == 0) { from = i; return stands[i]; }
        from = stands.Length;
        return limit <= 1 ? null : Pick(stands, crowd, limit);
    }

    private static int Mod(int value, int m) => ((value % m) + m) % m;

    private static HashSet<CellCoord>? StreetCellsNear(WorldState world, Building building)
    {
        var city = world.FindActiveCity(building.City);
        return city is null ? null : CityStreets.Of(world, city).Set;
    }
}
