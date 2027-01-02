using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#239/#241: onde há árvore para o corpo conduzido cortar madeira. A árvore é a que o cliente desenha (<c>scenery.gd</c>): terra seca,
/// fora do contorno das cidades (já crescido, mais uma célula de folga) e com o sorteio da célula abaixo de 16%; o motor diz onde cada
/// árvore está (o sorteio é função pura da célula, o mesmo <c>cell_hash</c> do cliente, travado por teste de paridade) e o cliente
/// desenha o que o motor aceita. A oferta <c>nature</c>/<c>gather</c> só aparece a até 1,5 m do tronco. Só lê; o limite das cidades
/// fica em memória enquanto os prédios, a calçada e a gente são os mesmos, conferidos uma vez por tick.</summary>
internal static class PlayerNature
{
    /// <summary>Chance de uma célula ter árvore (o <c>roll &lt; 0.16</c> do cliente).</summary>
    public const double TreeChance = 0.16;

    /// <summary>Até onde se alcança o tronco com o machado: 1,5 m (uma célula na escala de 1,5 m).</summary>
    public const double ReachMeters = 1.5;

    /// <summary>Uma árvore: a célula e o tronco em milésimos de célula absolutos (o jitter do cliente, ±0,3 célula).</summary>
    public readonly record struct Tree(CellCoord Cell, long FineX, long FineY);

    private sealed class Cache
    {
        public long Ms = -1, Hour = -1; // vale o tick (o instante); de um tick fino para o outro, enquanto os carimbos e a população forem os mesmos
        public long PavedStamp = -1;
        public int Shafts = -1; // #308: quantos poços havia quando a clareira foi feita
        public object? Ground;
        public List<(CityId City, long People)> People = [];
        public List<CityBounds> Cities = [];
        public List<ClearZone> Clear = [];
        private Dictionary<int, List<ClearZone>>? _rows; // as mesmas clareiras por linha: numa cidade grande são milhares, e cada árvore olhava todas
        private List<ClearZone>? _of;

        public bool IsClear(CellCoord cell)
        {
            if (_rows is not { } rows || !ReferenceEquals(_of, Clear))
            {
                rows = [];
                foreach (var zone in Clear)
                    for (int y = zone.Y; y < zone.Y + zone.Height; y++) (rows.TryGetValue(y, out var row) ? row : rows[y] = []).Add(zone);
                (_of, _rows) = (Clear, rows);
            }
            if (rows.TryGetValue(cell.Y, out var near))
                foreach (var zone in near)
                    if (zone.Contains(cell)) return true;
            return false;
        }

        public List<ClearZone> Boxes = []; // #639: a caixa da planta de cada prédio (sem margem)
        public Dictionary<(int, int), List<int>> BoxChunks = []; // #639: pedaço de BoxChunk células -> caixas que a copa mais larga alcança ali
        public List<ClearZone>? Crowded; // #639: as árvores que a regra natural poria e cuja copa entra num prédio (1×1), para o cliente
        public long BoxStamp = -1, BoxLayout = -1; // #639: as caixas só se refazem quando a lista ou a planta dos prédios muda
        public object? BoxList;
    }

    private const int BoxChunk = 16;

    /// <summary>#639 (AD-411): a caixa da planta de cada prédio (relativa à origem), memorizada pela instância e refeita se a orientação ou a
    /// forma mudam (as entradas da planta além do id e do tipo).</summary>
    private sealed record BoxMemo(int? Orientation, LivingWorld.Domain.Cities.Buildings.BuildingShape? Shape, ClearZone? Box);
    private static readonly ConditionalWeakTable<LivingWorld.Domain.Cities.Buildings.Building, BoxMemo> BoxOf = new();

    /// <summary>#258: um retângulo de células sem árvore (quintal limpo em volta dos prédios, rua e calçada): origem e tamanho.</summary>
    public readonly record struct ClearZone(int X, int Y, int Width, int Height)
    {
        public bool Contains(CellCoord cell) => cell.X >= X && cell.X < X + Width && cell.Y >= Y && cell.Y < Y + Height;
    }

    private static readonly ConditionalWeakTable<WorldState, Cache> Caches = new();

    /// <summary>O mesmo <c>Scenery.cell_hash</c> do cliente (inteiros de 64 bits, deslocamento aritmético): 0..1 por célula e sal.</summary>
    public static double CellHash(CellCoord cell, int salt = 0) => CellNoise.Of(cell, salt);

    /// <summary>#308: a cobertura do relevo sustenta árvore nesta célula: a mata cobre a encosta baixa, a rocha nua e o campo de altitude
    /// quase nada (<see cref="CoverRule.Trees"/>). Mundo sem relevo: sempre. O cliente recebe a mesma resposta em <c>/world/relief</c>.</summary>
    public static bool Wooded(MapGeology? relief, CellCoord coord) =>
        relief is null || (relief.HoldsTree(coord) && (relief.CoverOf(coord).Trees is not { } share || CellHash(coord, 11) < share));

    /// <summary>A árvore da célula, ou nula: seca, fora das cidades e sem prédio, com o sorteio do cliente.</summary>
    public static Tree? TreeAt(WorldState world, CellCoord coord)
    {
        if (CellHash(coord) >= TreeChance || !world.Map.TryGetCell(coord, out var cell) || cell.HasWater || !Wooded(world.Map.Geology, coord)) return null;
        foreach (var b in Known(world).Cities)
            if (coord.X >= b.Origin.X - 1 && coord.X <= b.Origin.X + b.Width && coord.Y >= b.Origin.Y - 1 && coord.Y <= b.Origin.Y + b.Height) return null;
        if (LivingWorld.Simulation.Cities.BuildingGroundIndex.Covered(world, coord)) return null;
        var known = Known(world);
        if (known.IsClear(coord)) return null; // #258: quintal limpo, rua e calçada: o cenário os declara
        long x = coord.X * (long)FinePose.PerCell + FinePose.PerCell / 2 + (long)Math.Round((CellHash(coord, 1) - 0.5) * 0.6 * FinePose.PerCell);
        long y = coord.Y * (long)FinePose.PerCell + FinePose.PerCell / 2 + (long)Math.Round((CellHash(coord, 2) - 0.5) * 0.6 * FinePose.PerCell);
        return CrownHitsBuilding(known, coord, x, y) ? null : new Tree(coord, x, y);
    }

    /// <summary>#639 (AD-411): a copa da árvore (o disco do raio da espécie e da idade em volta do tronco, visto de cima) entra na planta de
    /// algum prédio. Árvore não cresce atravessando parede nem telhado: com o prédio ali, a árvore daquela célula não existe (o cliente não
    /// a desenha, a obra não a corta). Vale em todo cenário (o quintal limpo de #258 é a mais, por regra do cenário).</summary>
    private static bool CrownHitsBuilding(Cache known, CellCoord coord, long x, long y)
    {
        if (known.Boxes.Count == 0 || !known.BoxChunks.TryGetValue((FloorDiv(coord.X, BoxChunk), FloorDiv(coord.Y, BoxChunk)), out var near)) return false;
        double r = CrownRadiusMeters(coord) / LivingWorld.Domain.Geography.WorldScale.CellMeters * FinePose.PerCell;
        double r2 = r * r;
        foreach (int i in near)
        {
            var box = known.Boxes[i];
            long x0 = box.X * (long)FinePose.PerCell, x1 = (box.X + box.Width) * (long)FinePose.PerCell;
            long y0 = box.Y * (long)FinePose.PerCell, y1 = (box.Y + box.Height) * (long)FinePose.PerCell;
            double dx = x < x0 ? x0 - x : x > x1 ? x - x1 : 0;
            double dy = y < y0 ? y0 - y : y > y1 ? y - y1 : 0;
            if (dx * dx + dy * dy < r2) return true;
        }
        return false;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;

    /// <summary>#639 (AD-411): o raio da copa da árvore da célula, em metros (espécie e porte da célula, como a altura).</summary>
    public static double CrownRadiusMeters(CellCoord cell) => TreeGrowthRules.Default.CrownRadiusMeters(SpeciesAt(cell), CellHash(cell, 3));

    /// <summary>#214 (AD-343): a espécie da árvore da célula (sorteio da célula, sal 7, pelos pesos de <see cref="TreeGrowthRules"/>).</summary>
    public static TreeSpecies SpeciesAt(CellCoord cell) => TreeGrowthRules.Default.SpeciesFor(CellHash(cell, 7));

    /// <summary>#214 (AD-343): a altura em metros da árvore da célula pela espécie e pela idade. O porte (sal 3) é o mesmo sorteio que dá a
    /// madeira (<see cref="Capacity"/>): a árvore mais velha é mais alta e rende mais.</summary>
    public static double HeightMeters(CellCoord cell) => TreeGrowthRules.Default.HeightMeters(SpeciesAt(cell), CellHash(cell, 3));

    /// <summary>#214: a árvore da célula já é adulta (passou da idade adulta da espécie).</summary>
    public static bool IsAdult(CellCoord cell) => TreeGrowthRules.Default.IsAdult(SpeciesAt(cell), CellHash(cell, 3));

    /// <summary>#243: a madeira de uma árvore inteira, em unidades: de 30% a 70% da casa de material do cenário
    /// (<c>HouseMaterialUnits</c>, 20 por padrão: 6 a 14), pelo mesmo sorteio que dá o porte da árvore no cliente (<c>cell_hash</c> sal 3):
    /// árvore maior rende mais. Função pura da célula.</summary>
    public static long Capacity(WorldState world, CellCoord cell) =>
        Math.Max(2, Math.Max(1, world.StreetRules.HouseMaterialUnits) * (30 + (long)(CellHash(cell, 3) * 40)) / 100);

    /// <summary>#243: quanto tempo a árvore leva para recuperar uma unidade de madeira: 30 dias do calendário (uma árvore derrubada de 10
    /// unidades volta inteira em 10 meses). Regra simples e determinística enquanto a flora (#199) não dá planta por planta.</summary>
    public static long RegrowMsPerUnit(WorldState world) => Math.Max(1, world.Calendar.HoursPerDay) * 30L * WorldMillis.PerHour;

    /// <summary>#243: a madeira que a árvore da célula tem agora: a inteira se ninguém a tocou; senão o que sobrou do último corte mais o
    /// que cresceu desde então (conta pura do livro e do relógio; nada por tick).</summary>
    public static long Left(WorldState world, CellCoord cell, long nowMs)
    {
        long cap = Capacity(world, cell);
        return world.Trees?.Find(cell.X, cell.Y) is { } cut ? Math.Min(cap, cut.Left + Math.Max(0, nowMs - cut.AtMs) / RegrowMsPerUnit(world)) : cap;
    }

    /// <summary>O estágio que o cliente desenha: <c>whole</c> (inteira), <c>cut</c> (cortada em parte: copa menor) ou <c>stump</c> (toco).</summary>
    public static string StageOf(long left, long capacity) => left >= capacity ? "whole" : left <= 0 ? "stump" : "cut";

    /// <summary>#243: tira até <paramref name="units"/> da madeira da árvore da célula, agora, e devolve quanto saiu (0 sem madeira). Registra no
    /// livro o que sobrou e de que instante volta a crescer; o livro solta as árvores que já voltaram inteiras. Quem corta (o corpo do
    /// jogador, o NPC da obra) tira da mesma árvore: o mundo é um só.</summary>
    public static long Take(WorldState world, CellCoord cell, long nowMs, long units)
    {
        if (units <= 0) return 0;
        long cap = Capacity(world, cell), rate = RegrowMsPerUnit(world);
        var book = world.TreeBook();
        bool fresh = book.Find(cell.X, cell.Y) is null; // ainda intocada: estava inteira
        var cut = book.Touch(cell.X, cell.Y);
        long left = cap;
        long since = nowMs;
        if (!fresh)
        {
            long grown = Math.Max(0, nowMs - cut.AtMs) / rate;
            left = Math.Min(cap, cut.Left + grown);
            since = left >= cap ? nowMs : cut.AtMs + grown * rate; // o que já cresceu pela metade da próxima unidade não se perde
        }
        long taken = Math.Min(units, left);
        left -= taken;
        cut.Left = left;
        cut.AtMs = since;
        for (int i = book.Cuts.Count - 1; i >= 0; i--) // as que já voltaram inteiras saem do livro
        {
            var other = book.Cuts[i];
            if (other == cut && left < cap) continue;
            if (other.Left + Math.Max(0, nowMs - other.AtMs) / rate >= Capacity(world, new CellCoord(other.X, other.Y))) book.Remove(other);
        }
        world.DropEmptyTrees();
        return taken;
    }

    /// <summary>Devolve à árvore a madeira que tirou e não pôde ser levada (o inverso exato de <see cref="Take"/> no mesmo instante).</summary>
    internal static void Give(WorldState world, CellCoord cell, long nowMs, long units)
    {
        if (world.Trees?.Find(cell.X, cell.Y) is not { } cut) return;
        cut.Left += units;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Trees));
    }

    /// <summary>A árvore viva (com madeira) mais perto de <paramref name="from"/>, até <paramref name="radius"/> células (anéis, menor
    /// distância; empate: menor linha, depois coluna); nula sem nenhuma. É a que os NPCs da obra vão cortar.</summary>
    public static CellCoord? NearestLive(WorldState world, CellCoord from, int radius)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        for (int r = 0; r <= radius; r++)
        {
            CellCoord? best = null;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var cell = new CellCoord(from.X + dx, from.Y + dy);
                    if (TreeAt(world, cell) is null || Left(world, cell, now) <= 0) continue;
                    if (best is null || cell.Y < best.Value.Y || (cell.Y == best.Value.Y && cell.X < best.Value.X)) best = cell;
                }
            if (best is not null) return best;
        }
        return null;
    }

    /// <summary>As árvores tocadas agora, com o que cada uma tem (a que já voltou inteira não aparece): o que o cliente desenha em lugar da
    /// regra natural. Ordem do livro (linha, coluna).</summary>
    public static IReadOnlyList<(CellCoord Cell, long Left, long Capacity)> Touched(WorldState world)
    {
        var list = new List<(CellCoord, long, long)>();
        if (world.Trees is not { } book) return list;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var cut in book.Cuts)
        {
            var cell = new CellCoord(cut.X, cut.Y);
            long cap = Capacity(world, cell), left = Left(world, cell, now);
            if (left < cap) list.Add((cell, left, cap));
        }
        return list;
    }

    /// <summary>A célula é mata: tem árvore.</summary>
    public static bool IsWild(WorldState world, MapCell cell, ResourceType resource) => TreeAt(world, cell.Coord) is not null;

    /// <summary>A árvore COM madeira mais perto ao alcance do corpo (do ponto fino ao tronco, <see cref="ReachMeters"/>); empate: menor linha, depois coluna.</summary>
    public static Tree? NearestWithinReach(WorldState world, CellCoord at, FinePose? fine)
    {
        var from = fine is { } f && f.CellX == at.X && f.CellY == at.Y ? f : new FinePose(at.X * FinePose.PerCell + 500, at.Y * FinePose.PerCell + 500, 0, 0, 0);
        double reach = ReachMeters / Math.Max(0.1, world.Players.CellM) * FinePose.PerCell; // milésimos de célula
        Tree? best = null;
        double bestD2 = double.MaxValue;
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                if (TreeAt(world, new CellCoord(at.X + dx, at.Y + dy)) is not { } tree || Left(world, tree.Cell, world.CurrentDate.TotalMilliseconds) <= 0) continue; // toco não oferece
                double ex = tree.FineX - from.X, ey = tree.FineY - from.Y, d2 = ex * ex + ey * ey;
                if (d2 > reach * reach || d2 >= bestD2) continue;
                (best, bestD2) = (tree, d2);
            }
        return best;
    }

    private static Cache Known(WorldState world)
    {
        var cache = Caches.GetOrCreateValue(world);
        long ms = world.CurrentDate.TotalMilliseconds;
        if (cache.Ms == ms && cache.PavedStamp == (world.Ground?.PavedStamp ?? 0)) return cache; // #1418: a obra que acaba neste mesmo tick também tira a árvore
        long hour = world.CurrentDate.TotalHours, stamp = world.BuildingsStamp, layout = LivingWorld.Domain.Cities.Buildings.Building.LayoutVersion;
        long paved = world.Ground?.PavedStamp ?? 0;
        bool turned = cache.Hour != hour, sameBuildings = cache.BoxStamp == stamp && cache.BoxLayout == layout && ReferenceEquals(cache.BoxList, world.Buildings);
        bool samePaving = cache.PavedStamp == paved && ReferenceEquals(cache.Ground, world.Ground);
        int shafts = world.Mines?.Shafts ?? 0;
        bool sameMines = cache.Shafts == shafts; // #308: o poço aberto no meio da hora também tira a árvore de cima dele
        bool samePeople = SamePeople(world, cache.People);
        cache.Ms = ms;
        // #771: no passo fino a hora tem centenas de ticks, e o prédio, a calçada ou o morador do meio dela mudam onde há árvore: o mundo reaberto já refazia a conta
        if (!turned && sameBuildings && samePaving && samePeople && sameMines) return cache;
        cache.Hour = hour;
        if (turned || !sameBuildings || !samePeople)
        {
            cache.Cities = [];
            foreach (var (city, people) in cache.People)
                cache.Cities.Add(LivingWorld.Simulation.Cities.CityOccupancy.ResolveGrownBounds(world, world.FindCity(city)!, people).Bounds);
        }
        if (turned || !sameBuildings || !samePaving || !sameMines)
        {
            var clear = ComputeClear(world);
            LivingWorld.Simulation.Cities.HillGround.AddClearings(world, clear);
            LivingWorld.Simulation.Railways.RailTrips.AddClearings(world, clear);
            cache.Clear = clear;
            (cache.PavedStamp, cache.Ground, cache.Shafts) = (paved, world.Ground, shafts);
        }
        if (!sameBuildings)
        {
            ComputeBoxes(world, cache);
            (cache.BoxStamp, cache.BoxLayout, cache.BoxList) = (stamp, layout, world.Buildings);
        }
        cache.Crowded = null;
        return cache;
    }

    /// <summary>As cidades ativas e a gente de cada uma ainda são as de <paramref name="known"/>; senão, passa a ser a de agora.</summary>
    private static bool SamePeople(WorldState world, List<(CityId City, long People)> known)
    {
        int i = 0;
        bool same = true;
        foreach (var city in world.ActiveCities())
        {
            var now = (city.Id, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(world, city.Id));
            if (i == known.Count) { known.Add(now); same = false; }
            else if (known[i] != now) { known[i] = now; same = false; }
            i++;
        }
        if (i < known.Count) { known.RemoveRange(i, known.Count - i); same = false; }
        return same;
    }

    /// <summary>#639: a caixa da planta de cada prédio posto e, por pedaço do mapa, as caixas que a copa mais larga da tabela alcança dali
    /// (o teste da árvore olha só essas). Em ordem da lista de prédios.</summary>
    private static void ComputeBoxes(WorldState world, Cache cache)
    {
        cache.Boxes = [];
        cache.BoxChunks = [];
        int reach = (int)Math.Ceiling(TreeGrowthRules.Default.MaxCrownRadiusMeters() / LivingWorld.Domain.Geography.WorldScale.CellMeters) + 1;
        foreach (var building in world.Buildings)
        {
            if (FootprintBox(building) is not { } box) continue;
            int index = cache.Boxes.Count;
            cache.Boxes.Add(box);
            for (int cy = FloorDiv(box.Y - reach, BoxChunk); cy <= FloorDiv(box.Y + box.Height + reach, BoxChunk); cy++)
                for (int cx = FloorDiv(box.X - reach, BoxChunk); cx <= FloorDiv(box.X + box.Width + reach, BoxChunk); cx++)
                {
                    if (!cache.BoxChunks.TryGetValue((cx, cy), out var list)) cache.BoxChunks[(cx, cy)] = list = [];
                    list.Add(index);
                }
        }
    }

    /// <summary>A caixa (células absolutas) da planta do prédio posto; nula sem posição ou sem planta.</summary>
    private static ClearZone? FootprintBox(LivingWorld.Domain.Cities.Buildings.Building building)
    {
        if (building.Position is not { } origin) return null;
        if (!BoxOf.TryGetValue(building, out var memo) || memo.Orientation != building.Orientation || !Nullable.Equals(memo.Shape, building.Shape))
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var cell in LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(building))
            {
                minX = Math.Min(minX, cell.Cell.X); maxX = Math.Max(maxX, cell.Cell.X);
                minY = Math.Min(minY, cell.Cell.Y); maxY = Math.Max(maxY, cell.Cell.Y);
            }
            memo = new BoxMemo(building.Orientation, building.Shape, minX == int.MaxValue ? null : new ClearZone(minX, minY, maxX - minX + 1, maxY - minY + 1));
            BoxOf.AddOrUpdate(building, memo);
        }
        return memo.Box is { } rel ? new ClearZone(origin.X + rel.X, origin.Y + rel.Y, rel.Width, rel.Height) : null;
    }

    /// <summary>#258: onde o cenário diz que não há árvore: o entorno de cada prédio (a caixa da planta mais <c>ClearAroundBuildingsCells</c>) e as células com
    /// calçamento (rua e calçada), em faixas por linha. Vazio sem a regra: o mundo de antes não paga nada.</summary>
    private static List<ClearZone> ComputeClear(WorldState world)
    {
        var rules = world.StreetRules;
        var zones = new List<ClearZone>();
        if (rules.ClearAroundBuildingsCells <= 0) return zones;
        int margin = rules.ClearAroundBuildingsCells;
        foreach (var area in rules.ClearAreas ?? [])
            zones.Add(new ClearZone(area[0], area[1], area[2], area[3])); // a forma já foi conferida ao ler o cenário
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin) continue;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var cell in LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(building))
            {
                minX = Math.Min(minX, cell.Cell.X); maxX = Math.Max(maxX, cell.Cell.X);
                minY = Math.Min(minY, cell.Cell.Y); maxY = Math.Max(maxY, cell.Cell.Y);
            }
            if (minX == int.MaxValue) continue;
            zones.Add(new ClearZone(origin.X + minX - margin, origin.Y + minY - margin, maxX - minX + 1 + 2 * margin, maxY - minY + 1 + 2 * margin));
        }

        if (world.Ground is { } ground && world.StreetsOn)
            for (int y = 0; y < ground.Height; y++)
            {
                int runStart = -1;
                for (int x = 0; x <= ground.Width; x++)
                {
                    bool paved = x < ground.Width && ground.PavingAt(y * ground.Width + x) != LivingWorld.Simulation.Cities.Streets.GroundSurface.None;
                    if (paved && runStart < 0) runStart = x;
                    else if (!paved && runStart >= 0) { zones.Add(new ClearZone(runStart, y, x - runStart, 1)); runStart = -1; }
                }
            }
        return zones;
    }

    /// <summary>#258: as zonas sem árvore agora, para o cliente não desenhar árvore onde o motor não a aceita. #639: mais uma zona 1×1 por
    /// árvore da regra natural cuja copa entra num prédio (o cliente esconde a mesma árvore que o motor não aceita).</summary>
    public static IReadOnlyList<ClearZone> Clear(WorldState world)
    {
        var known = Known(world);
        if (known.Crowded is null)
        {
            var found = new SortedSet<(int Y, int X)>();
            int reach = (int)Math.Ceiling(TreeGrowthRules.Default.MaxCrownRadiusMeters() / LivingWorld.Domain.Geography.WorldScale.CellMeters) + 1;
            foreach (var box in known.Boxes)
                for (int y = box.Y - reach; y < box.Y + box.Height + reach; y++)
                    for (int x = box.X - reach; x < box.X + box.Width + reach; x++)
                    {
                        var cell = new CellCoord(x, y);
                        if (found.Contains((y, x)) || CellHash(cell) >= TreeChance || !world.Map.TryGetCell(cell, out var mapCell) || mapCell.HasWater || !Wooded(world.Map.Geology, cell)) continue;
                        if (TreeAt(world, cell) is null && WouldBeTreeButForCrown(world, known, cell)) found.Add((y, x));
                    }
            known.Crowded = found.Select(c => new ClearZone(c.X, c.Y, 1, 1)).ToList();
        }
        return known.Crowded.Count == 0 ? known.Clear : [.. known.Clear, .. known.Crowded];
    }

    /// <summary>#639: a célula teria árvore pela regra natural (fora das cidades, sem chão do jogador, fora das zonas limpas) e só a copa a tira.</summary>
    private static bool WouldBeTreeButForCrown(WorldState world, Cache known, CellCoord coord)
    {
        foreach (var b in known.Cities)
            if (coord.X >= b.Origin.X - 1 && coord.X <= b.Origin.X + b.Width && coord.Y >= b.Origin.Y - 1 && coord.Y <= b.Origin.Y + b.Height) return false;
        if (PlayerGround.At(world, coord) is not null) return false;
        return !known.IsClear(coord);
    }
}
