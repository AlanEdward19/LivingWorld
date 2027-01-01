using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.World;

/// <summary>#308 (ADR-0072): o relevo e o subsolo que o motor usa, para o cliente desenhar e para quem quer olhar o corte do chão. Só
/// leitura. Mundo sem relevo contínuo responde <c>width</c> 0: o cliente fica com o chão plano de sempre.</summary>
public static class ReliefEndpoints
{
    /// <summary>Quantas células em volta da planta do prédio a terraplenagem leva até voltar à encosta.</summary>
    private const int PadMargin = 1, PadBlend = 3;

    /// <summary>Profundidade do corte que <c>/world/ground</c> mostra, em metros.</summary>
    private const double CoreDepthM = 30;

    /// <summary>Sem gruta na célula (cm).</summary>
    private const short NoCave = short.MinValue;

    public static void MapReliefEndpoints(this WebApplication app, WorldHost host, object gate, PresentationNameResolver names)
    {
        app.MapGet("/world/relief", () => { lock (gate) return Results.Ok(Of(host.Current)); });
        app.MapGet("/world/mines", () => { lock (gate) return Results.Ok(new { mines = MinesOf(host.Current, names.For(host.Current)) }); });
        app.MapGet("/world/ground", (int x, int y) =>
        {
            lock (gate) return CoreOf(host.Current, new CellCoord(x, y), names.For(host.Current)) is { } core ? Results.Ok(core) : Results.NotFound();
        });
        app.MapGet("/world/section", (int y) =>
        {
            lock (gate) return SectionOf(host.Current, y, names.For(host.Current)) is { } section ? Results.Ok(section) : Results.NotFound();
        });
    }

    /// <summary><see cref="Corners"/>: a altura do chão em cada canto de célula, em metros sobre o terraço da primeira vila, já com o chão
    /// dos prédios nivelado (Float32 little-endian, <c>Width + 1</c> por linha, base64); o canto que toca a água fica no nível dela.
    /// <see cref="Rock"/>: a rocha à mostra (0 = coberta de solo; senão <c>RockKind</c>). <see cref="Treeless"/>: 1 onde a cobertura não sustenta árvore. <see cref="CaveFloors"/>: o piso da gruta em cm, −32768 onde não há (vazio sem gruta no mapa).
    /// <see cref="CaveBeds"/>: os lugares de dormir de cada gruta (sem os que ficam sob um prédio), na ordem de <see cref="CaveMouths"/>. #1427:
    /// <see cref="SeaLevelMeters"/> e <see cref="Sea"/> (1 na célula de mar; ali o canto tem a altura do fundo) só em mundo com mar.</summary>
    public sealed record ReliefView(
        string Version, int Width, int Height, double CellMeters, string Corners, string Rock, string Treeless, string CaveFloors, double CaveHeightMeters,
        IReadOnlyList<ReliefSpot> CaveMouths, IReadOnlyList<IReadOnlyList<ReliefSpot>> CaveBeds,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? SeaLevelMeters = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sea = null);

    public sealed record ReliefSpot(int X, int Y);

    /// <summary>Uma célula aberta pela mina: <see cref="Dug"/> 0–1000 do trabalho até o veio, <see cref="Left"/> unidades por tirar;
    /// <see cref="Heap"/>: o monte de rejeito do poço, como está hoje.</summary>
    public sealed record MineCutView(int X, int Y, double DepthMeters, int Dug, int ResourceId, string? ResourceName, long Left, bool Shaft, SpoilHeapView? Heap);

    /// <summary>O cone de rejeito: a célula do centro, o raio e a altura.</summary>
    public sealed record SpoilHeapView(int X, int Y, double RadiusMeters, double HeightMeters);

    public sealed record MineView(long WorkplaceId, bool Spent, ReliefSpot? Mouth, IReadOnlyList<MineCutView> Cuts);

    public sealed record GroundLayerView(string Kind, string? Rock, int? ResourceId, string? ResourceName, double TopMeters, double BottomMeters);

    /// <summary>O corte de uma célula, da superfície para baixo.</summary>
    public sealed record GroundCoreView(
        int X, int Y, double HeightMeters, double ElevationMeters, double Slope, double WaterTableMeters, double Fertility, bool Outcrop,
        IReadOnlyList<GroundLayerView> Layers);

    /// <summary>O corte vertical do mapa ao longo de uma linha de células (oeste a leste): uma coluna por célula, todas até a mesma altura <see cref="BaseMeters"/>.</summary>
    public sealed record SectionView(int Y, double CellMeters, double BaseMeters, IReadOnlyList<SectionColumn> Columns);

    public sealed record SectionColumn(double HeightMeters, double WaterTableMeters, bool Water, IReadOnlyList<GroundLayerView> Layers);

    private sealed class Cached { public ulong Plants; public ReliefView? View; }
    private static readonly ConditionalWeakTable<MapGeology, Cached> Cache = new();
    private static readonly ReliefView Flat = new("", 0, 0, WorldScale.CellMeters, "", "", "", "", 0, [], []);

    public static ReliefView Of(WorldState world)
    {
        if (world.Map.Geology is not { } g) return Flat;
        var cached = Cache.GetOrCreateValue(g);
        ulong plants = PlantsOf(world);
        if (cached.View is { } ready && cached.Plants == plants) return ready;
        cached.Plants = plants;
        var corners = Corners(world, g);
        int n = g.Width * g.Height;
        var packed = new byte[corners.Length * 4];
        var rock = new byte[n];
        var treeless = new byte[n];
        var caves = new byte[n * 2];
        bool anyCave = false;
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < corners.Length; i++)
        {
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(corners[i])) * 1099511628211UL;
            BinaryPrimitives.WriteSingleLittleEndian(packed.AsSpan(i * 4), corners[i]);
        }
        var sea = g.HasSea ? new byte[n] : null;
        for (int i = 0; i < n; i++)
        {
            var cell = new CellCoord(i % g.Width, i / g.Width);
            if (sea is not null && g.IsSea(cell)) sea[i] = 1;
            rock[i] = g.HasBareRock(cell) ? (byte)g.RockAt(cell, MapGeology.BareSoilM) : (byte)0;
            treeless[i] = PlayerNature.Wooded(g, cell) ? (byte)0 : (byte)1;
            var cave = g.CaveAt(cell);
            anyCave |= cave is not null;
            BinaryPrimitives.WriteInt16LittleEndian(caves.AsSpan(i * 2), cave is { } c ? Cm(c.FloorM) : NoCave);
        }
        return cached.View = new ReliefView(hash.ToString("x16"), g.Width, g.Height, WorldScale.CellMeters, Convert.ToBase64String(packed),
            Convert.ToBase64String(rock), Convert.ToBase64String(treeless), anyCave ? Convert.ToBase64String(caves) : "", anyCave ? MapGeology.CaveHeightM : 0,
            g.CaveMouths.Select(m => new ReliefSpot(m.X, m.Y)).ToList(),
            g.Caves.Select(c => (IReadOnlyList<ReliefSpot>)c.Beds.Where(b => !BuildingGroundIndex.Covered(world, b)).Select(b => new ReliefSpot(b.X, b.Y)).ToList()).ToList(),
            sea is null ? null : Math.Round(g.SeaLevelM, 3), sea is null ? null : Convert.ToBase64String(sea));
    }

    /// <summary>O que o nivelamento lê dos prédios: quem está onde, virado para onde e com que planta (a obra do morador a muda sem mudar a contagem).</summary>
    private static ulong PlantsOf(WorldState world)
    {
        ulong hash = 14695981039346656037UL;
        void Mix(long v) => hash = (hash ^ (ulong)v) * 1099511628211UL;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } at) continue;
            Mix(building.Id.Value);
            Mix(((long)at.X << 32) ^ (uint)at.Y);
            Mix(((long)(building.Edit?.Version ?? -1) << 8) ^ (building.Orientation ?? -1));
        }
        return hash;
    }

    /// <summary>A altura do chão em cada canto de célula, com os lotes nivelados: todo canto da planta de um prédio fica no patamar dele, sem vão
    /// nem parede enterrada, também entre vizinhos de patamares diferentes.</summary>
    public static float[] Corners(WorldState world, MapGeology g)
    {
        var lots = LotsOf(world, g);
        var corners = Averages(Levelled(lots, g), g);
        foreach (var (cells, level) in lots)
            foreach (var cell in cells)
                for (int k = 0; k < 4; k++) corners[(cell.Y + k / 2) * (g.Width + 1) + cell.X + k % 2] = level;
        return corners;
    }

    /// <summary>A altura em cada canto: a média das células em volta (só as com água, se alguma a tem: o rio fica nivelado de margem a margem).</summary>
    private static float[] Averages(float[] heights, MapGeology g)
    {
        int nx = g.Width + 1, ny = g.Height + 1;
        var corners = new float[nx * ny];
        for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                float sum = 0, wet = 0;
                int count = 0, wetCount = 0;
                for (int dy = -1; dy <= 0; dy++)
                    for (int dx = -1; dx <= 0; dx++)
                    {
                        var cell = new CellCoord(x + dx, y + dy);
                        if (g.IndexOf(cell) is not (>= 0 and var at)) continue;
                        sum += heights[at];
                        count++;
                        if (!g.IsWater(cell) || g.IsSea(cell)) continue; // o fundo do mar é encosta: não nivela
                        wet += heights[at];
                        wetCount++;
                    }
                corners[y * nx + x] = wetCount > 0 ? wet / wetCount : sum / count;
            }
        return corners;
    }

    private static short Cm(double meters) => (short)Math.Clamp(Math.Round(meters * 100, MidpointRounding.AwayFromZero), short.MinValue + 1, short.MaxValue);

    /// <summary>As plantas postas (com as células que o morador acrescentou), com o patamar de cada uma: a altura média dela. As que se tocam dividem cantos do chão e por isso dividem o
    /// patamar (o da média de todas).</summary>
    private static List<(List<CellCoord> Cells, float Level)> LotsOf(WorldState world, MapGeology g)
    {
        var plants = new List<List<CellCoord>>();
        var owner = new Dictionary<CellCoord, int>();
        var group = new List<int>();
        int Root(int i) { while (group[i] != i) i = group[i]; return i; }
        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value))
        {
            if (building.Position is not { } origin) continue;
            var cells = BuildingLayoutCache.Of(building).Layout.FloorLayouts[0].Cells.Select(c => new CellCoord(origin.X + c.Cell.X, origin.Y + c.Cell.Y))
                .Where(c => g.IndexOf(c) >= 0).Distinct().ToList();
            if (cells.Count == 0) continue;
            int me = plants.Count;
            plants.Add(cells);
            group.Add(me);
            foreach (var cell in cells)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (owner.TryGetValue(new CellCoord(cell.X + dx, cell.Y + dy), out int other) && Root(other) is var root && root != Root(me))
                            group[Math.Max(root, Root(me))] = Math.Min(root, Root(me));
            foreach (var cell in cells) owner.TryAdd(cell, me);
        }
        var sums = new Dictionary<int, (double Height, int Count)>();
        for (int i = 0; i < plants.Count; i++)
        {
            var (height, count) = sums.GetValueOrDefault(Root(i));
            sums[Root(i)] = (height + plants[i].Sum(c => g.HeightM(c)), count + plants[i].Count);
        }
        return plants.Select((cells, i) => (cells, (float)(sums[Root(i)].Height / sums[Root(i)].Count))).ToList();
    }

    /// <summary>As alturas com cada prédio assente no patamar dele, que volta à encosta em poucas células. Quem construiu cortou e aterrou o
    /// lote: sem isso a casa na encosta flutuaria de um lado e afundaria do outro.</summary>
    private static float[] Levelled(List<(List<CellCoord> Cells, float Level)> lots, MapGeology g)
    {
        var heights = new float[g.Width * g.Height];
        for (int i = 0; i < heights.Length; i++) heights[i] = g.HeightAt(i);
        var nearest = new Dictionary<int, (int Ring, float Level)>();
        const int reach = PadMargin + PadBlend;
        foreach (var (cells, level) in lots)
        {
            if (cells.All(c => g.IsTerrace(c))) continue;
            foreach (var cell in cells)
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int at = g.IndexOf(new CellCoord(cell.X + dx, cell.Y + dy));
                        int ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        if (at >= 0 && (!nearest.TryGetValue(at, out var known) || ring < known.Ring)) nearest[at] = (ring, level);
                    }
        }
        foreach (var (at, (ring, level)) in nearest)
        {
            float natural = heights[at];
            float share = ring <= PadMargin ? 1f : 1f - (ring - PadMargin) / (PadBlend + 1f);
            heights[at] = natural + (level - natural) * share;
        }
        return heights;
    }

    private static List<MineView> MinesOf(WorldState world, PresentationNames names) => world.Mines is not { } book ? [] : book.Mines.Select(m => new MineView(
        m.Workplace, m.Spent, m.Mouth is { } at ? new ReliefSpot(at.X, at.Y) : null,
        m.Cuts.Select(c => new MineCutView(c.X, c.Y, c.DepthCm / 100.0, c.Work <= 0 ? 1000 : (int)(1000 - 1000 * c.WorkLeft / c.Work), c.Ore, names.Resource(c.Ore), c.Left, c.Shaft, HeapOf(c))).ToList()))
        .ToList();

    private static SpoilHeapView? HeapOf(MineCut cut) => MineSpoil.RadiusM(cut) is > 0 and var radius
        ? new SpoilHeapView(cut.SpoilX, cut.SpoilY, Math.Round(radius, 2), Math.Round(radius * MineSpoil.HeightPerRadius, 2)) : null;

    private static GroundCoreView? CoreOf(WorldState world, CellCoord cell, PresentationNames names)
    {
        if (world.Map.Geology is not { } g || g.IndexOf(cell) < 0) return null;
        return new GroundCoreView(cell.X, cell.Y, Math.Round(g.HeightM(cell), 2), Math.Round(g.ElevationM(cell), 1), Math.Round(g.Slope(cell), 3),
            Math.Round(g.WaterTableM(cell), 2), Math.Round(g.Fertility(cell), 3), g.Outcrops(cell),
            LayersOf(g, cell, names, CoreDepthM));
    }

    private static List<GroundLayerView> LayersOf(MapGeology g, CellCoord cell, PresentationNames names, double depthM) => g.Column(cell, depthM).Select(l => new GroundLayerView(
        l.Kind, l.Rock == RockKind.None ? null : l.Rock.ToString().ToLowerInvariant(), l.Kind == "ore" ? l.ResourceId : null,
        l.Kind == "ore" ? names.Resource(l.ResourceId) : null, Math.Round(l.TopM, 2), Math.Round(l.BottomM, 2))).ToList();

    private static SectionView? SectionOf(WorldState world, int y, PresentationNames names)
    {
        if (world.Map.Geology is not { } g || y < 0 || y >= g.Height) return null;
        double lowest = Enumerable.Range(0, g.Width).Min(x => g.HeightM(new CellCoord(x, y))) - CoreDepthM;
        var columns = new List<SectionColumn>(g.Width);
        for (int x = 0; x < g.Width; x++)
        {
            var cell = new CellCoord(x, y);
            columns.Add(new SectionColumn(Math.Round(g.HeightM(cell), 2), Math.Round(g.WaterTableM(cell), 2), g.IsWater(cell), LayersOf(g, cell, names, g.HeightM(cell) - lowest)));
        }
        return new SectionView(y, WorldScale.CellMeters, Math.Round(lowest, 2), columns);
    }
}
