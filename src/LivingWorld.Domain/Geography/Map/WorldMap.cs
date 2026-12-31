using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Geography.Map;

/// <summary>Geografia do mundo: grid de células, regiões, catálogo, custo de
/// deslocamento e âncoras de assentamento. Value-object-like — imutável após construção.
/// Os índices de consulta (célula→região, região→vizinhas) são reconstruídos a cada
/// construção/rehidratação a partir dos dados canônicos abaixo; nunca são, eles próprios,
/// serializados — não há nada extra para classificar como volátil no hash.</summary>
public sealed class WorldMap
{
    public int Width { get; }
    public int Height { get; }
    public ulong Seed { get; }
    public GeographyCatalog Catalog { get; }
    public CostWeights Cost { get; }
    public IReadOnlyList<MapCell> Cells { get; }
    public IReadOnlyList<Region> Regions { get; }
    public IReadOnlyList<SettlementAnchor> Settlements { get; }

    /// <summary>#308 (ADR-0072): o relevo contínuo e o subsolo; nulo no mapa autorado e no mundo sem o bloco <c>Relief</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MapGeology? Geology { get; }

    private readonly Dictionary<CellCoord, MapCell> _cellByCoord;
    private readonly Dictionary<CellCoord, RegionId> _regionByCell;
    private readonly Dictionary<RegionId, List<RegionId>> _neighborsByRegion;

    public WorldMap(
        int width, int height, ulong seed, GeographyCatalog catalog, CostWeights cost,
        IReadOnlyList<MapCell> cells, IReadOnlyList<Region> regions, IReadOnlyList<SettlementAnchor> settlements,
        MapGeology? geology = null)
    {
        Geology = geology;
        Width = width;
        Height = height;
        Seed = seed;
        Catalog = catalog;
        Cost = cost;
        Cells = cells;
        Regions = regions;
        Settlements = settlements;

        _cellByCoord = cells.ToDictionary(c => c.Coord);
        _regionByCell = regions.SelectMany(r => r.Cells.Select(c => (c, r.Id))).ToDictionary(t => t.c, t => t.Id);
        _neighborsByRegion = BuildNeighbors(regions, _regionByCell);

        // Grade densa (índice y*Width+x) para a leitura quente de clima por célula: o mapa é
        // imutável e validado como grid completo, então array substitui dois lookups de dicionário.
        _tempGrid = new float[width * height];
        _regionGrid = new int[width * height];
        Array.Fill(_regionGrid, int.MinValue);
        foreach (var cell in cells)
        {
            if (cell.Coord.X < 0 || cell.Coord.X >= width || cell.Coord.Y < 0 || cell.Coord.Y >= height) continue;
            int index = cell.Coord.Y * width + cell.Coord.X;
            _tempGrid[index] = cell.Temperature;
            if (_regionByCell.TryGetValue(cell.Coord, out var region))
                _regionGrid[index] = region.Value;
        }
    }

    private readonly float[] _tempGrid;
    private readonly int[] _regionGrid;

    /// <summary>Temperatura base e região da célula, em O(1). False se a célula não existe ou não
    /// pertence a região — o mesmo caso em que <see cref="TryGetCell"/>/<see cref="RegionOf"/> não resolveriam.</summary>
    public bool TryGetBaseClimate(CellCoord coord, out float temperature, out RegionId region)
    {
        if (coord.X >= 0 && coord.X < Width && coord.Y >= 0 && coord.Y < Height)
        {
            int index = coord.Y * Width + coord.X;
            int regionValue = _regionGrid[index];
            if (regionValue != int.MinValue)
            {
                temperature = _tempGrid[index];
                region = new RegionId(regionValue);
                return true;
            }
        }

        temperature = 0;
        region = default;
        return false;
    }

    /// <summary>Memo de <see cref="MapPathfinder.ShortestCost"/>: o mapa é imutável, então o menor
    /// custo entre duas células nunca muda. Consultado por NPC a cada decisão; sem isso, cada
    /// consulta rodava um Dijkstra completo.</summary>
    internal ConcurrentDictionary<(CellCoord Start, CellCoord Goal), Result<double>> ShortestCostCache { get; } = new();

    private Lazy<Dictionary<CellCoord, int>>? _componentLabels;

    /// <summary>Componente conexa (8-vizinhança, mesma do pathfinder) de cada célula, calculada uma vez:
    /// o mapa é imutável. Alcançar uma célula a partir de outra é pertencer à mesma componente.</summary>
    internal Dictionary<CellCoord, int> ComponentLabels =>
        (_componentLabels ??= new Lazy<Dictionary<CellCoord, int>>(
            () => MapPathfinder.LabelComponents(this), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private Lazy<int[]?>? _componentGrid;

    /// <summary>AD-287 (#245): as mesmas componentes de <see cref="ComponentLabels"/> em grade densa (índice y*Width+x; −1 fora do
    /// mapa), 4 bytes por célula em vez de uma entrada de dicionário: o passeio curto pergunta "alcança?" e montar o dicionário do
    /// mapa inteiro custava ~2 MB na primeira pergunta. Nulo se alguma célula cai fora de Width × Height (aí vale o dicionário).</summary>
    internal int[]? ComponentGrid =>
        (_componentGrid ??= new Lazy<int[]?>(
            () => MapPathfinder.LabelComponentGrid(this), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    /// <summary>#308: dá para levantar casa ou abrir rua aqui: seco e, com relevo contínuo, num declive em que se constrói.</summary>
    public bool IsBuildable(MapCell cell) => !cell.HasWater && (Geology is null || Geology.IsBuildable(cell.Coord));

    /// <summary>#1427: água que se bebe: rio, lago ou fonte, nunca o mar.</summary>
    public bool IsFresh(MapCell cell) => cell.HasWater && Geology?.IsSea(cell.Coord) != true;

    /// <summary>#308: a altura da célula na conta da subida: metros com relevo contínuo; sem ele, os degraus de altitude.</summary>
    public float ClimbHeight(MapCell cell) => Geology is { } g ? (float)g.HeightM(cell.Coord) : cell.Altitude;

    /// <summary>#308: quanto custa cada unidade de <see cref="ClimbHeight"/> subida: a regra de Naismith por metro com relevo contínuo;
    /// sem ele, o peso do cenário. Descer não custa a mais.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double ClimbWeight => Geology is null ? Cost.AltitudeWeight : Cost.Base * MapGeology.ClimbEffort / WorldScale.CellMeters;

    public MapCell CellAt(CellCoord coord) => _cellByCoord[coord];

    public bool TryGetCell(CellCoord coord, out MapCell cell) => _cellByCoord.TryGetValue(coord, out cell!);

    public RegionId RegionOf(CellCoord coord) => _regionByCell[coord];

    public IReadOnlyList<CellCoord> CellsOf(RegionId region) =>
        Regions.Single(r => r.Id == region).Cells;

    public IReadOnlyList<RegionId> NeighborsOf(RegionId region) => _neighborsByRegion[region];

    /// <summary>Constrói e valida: falha rápido no primeiro campo inválido,
    /// nomeando o campo — nunca explode depois de o mundo já existir.</summary>
    public static Result<WorldMap> Create(
        int width, int height, ulong seed, GeographyCatalog catalog, CostWeights cost,
        IReadOnlyList<MapCell> cells, IReadOnlyList<Region> regions, IReadOnlyList<SettlementAnchor> settlements,
        MapGeology? geology = null)
    {
        if (width <= 0 || height <= 0)
            return Result<WorldMap>.Fail($"Width/Height: dimensões devem ser positivas ({width}x{height})");

        if (cost.Base <= 0)
            return Result<WorldMap>.Fail("CostWeights.Base: deve ser positivo");
        if (cost.AltitudeWeight < 0)
            return Result<WorldMap>.Fail("CostWeights.AltitudeWeight: não pode ser negativo");
        foreach (var (terrainId, weight) in cost.TerrainWeight)
            if (weight <= 0)
                return Result<WorldMap>.Fail($"CostWeights.TerrainWeight[{terrainId}]: deve ser positivo");

        var expected = new HashSet<CellCoord>();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                expected.Add(new CellCoord(x, y));

        var seen = new HashSet<CellCoord>();
        foreach (var cell in cells)
        {
            if (!expected.Contains(cell.Coord))
                return Result<WorldMap>.Fail($"Cells: célula {cell.Coord} fora do grid {width}x{height}");
            if (!seen.Add(cell.Coord))
                return Result<WorldMap>.Fail($"Cells: célula {cell.Coord} duplicada");
            if (!catalog.IsValidTerrain(cell.Terrain))
                return Result<WorldMap>.Fail($"Cells[{cell.Coord}].Terrain: id {cell.Terrain.Id} inválido ou Unset");
            if (!catalog.IsValidBiome(cell.Biome))
                return Result<WorldMap>.Fail($"Cells[{cell.Coord}].Biome: id {cell.Biome.Id} inválido");
            foreach (var resource in cell.Resources)
                if (!catalog.IsValidResource(resource))
                    return Result<WorldMap>.Fail($"Cells[{cell.Coord}].Resources: id {resource.Id} inválido");
        }

        if (seen.Count != expected.Count)
            return Result<WorldMap>.Fail($"Cells: grid {width}x{height} incompleto ({seen.Count}/{expected.Count} células)");

        var regionCells = new HashSet<CellCoord>();
        foreach (var region in regions)
            foreach (var coord in region.Cells)
                if (!regionCells.Add(coord))
                    return Result<WorldMap>.Fail($"Regions: célula {coord} pertence a mais de uma região");

        if (regionCells.Count != expected.Count || !regionCells.SetEquals(expected))
            return Result<WorldMap>.Fail("Regions: nem toda célula do grid pertence a exatamente uma região");

        foreach (var settlement in settlements)
        {
            if (!expected.Contains(settlement.Cell))
                return Result<WorldMap>.Fail($"Settlements[{settlement.Name}]: célula {settlement.Cell} fora do grid {width}x{height}");
            foreach (var street in settlement.Streets)
                if (!expected.Contains(street))
                    return Result<WorldMap>.Fail($"Settlements[{settlement.Name}].Streets: célula {street} fora do grid {width}x{height}");
        }

        return Result<WorldMap>.Ok(new WorldMap(width, height, seed, catalog, cost, cells, regions, settlements, geology));
    }

    private static Dictionary<RegionId, List<RegionId>> BuildNeighbors(
        IReadOnlyList<Region> regions, Dictionary<CellCoord, RegionId> regionByCell)
    {
        var result = regions.ToDictionary(r => r.Id, _ => new HashSet<RegionId>());
        int[] dx = [1, -1, 0, 0];
        int[] dy = [0, 0, 1, -1];

        foreach (var region in regions)
        {
            foreach (var coord in region.Cells)
            {
                for (int i = 0; i < 4; i++)
                {
                    var neighborCoord = new CellCoord(coord.X + dx[i], coord.Y + dy[i]);
                    if (regionByCell.TryGetValue(neighborCoord, out var neighborRegion) && neighborRegion != region.Id)
                        result[region.Id].Add(neighborRegion);
                }
            }
        }

        return result.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
    }
}
