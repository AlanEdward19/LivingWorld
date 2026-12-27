using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Geography.Map;

/// <summary>Gerador procedural de mapa: mesma seed → mesmo mapa, sempre via
/// <see cref="WorldRng"/> (nunca System.Random). Garante zero células <see cref="TerrainType.Unset"/> —
/// todo terreno vem de <paramref name="catalog"/>.</summary>
public static class MapGenerator
{
    /// <param name="relief">#310: o relevo herdado da tectônica do planeta (base e amplitude do lugar). Nulo = o mapa de sempre
    /// (altitude 0–9 sorteada, byte a byte). Com relevo, o mesmo sorteio por célula vira base + parte da amplitude: terreno,
    /// bioma, água e recursos não mudam, só a altitude (e a temperatura base que dela deriva).</param>
    public static Result<WorldMap> Generate(
        ulong seed, int width, int height, int regionSize,
        GeographyCatalog catalog, CostWeights cost, IReadOnlyList<SettlementAnchor> settlements, MapRelief? relief = null,
        IReadOnlyList<CellCoord>? dryAnchors = null)
    {
        if (catalog.TerrainIds.Count == 0)
            return Result<WorldMap>.Fail("Catalog.TerrainIds: precisa de ao menos um terreno para gerar");

        var terrainIds = catalog.TerrainIds.OrderBy(id => id).ToArray();
        var biomeIds = catalog.BiomeIds.OrderBy(id => id).ToArray();
        var resourceIds = catalog.ResourceIds.OrderBy(id => id).ToArray();
        var rng = new WorldRng(seed);
        // #637 (AD-411): a água vem da hidrologia (riacho na mata da borda e nascentes raras), num stream próprio
        // a âncora de cada assentamento fica seca (a do cenário e, no mundo de código, a vila que nasce depois em dryAnchors)
        var water = Hydrology.Generate(seed, width, height, settlements.Select(s => s.Cell).Concat(dryAnchors ?? []).ToList());

        var cells = new List<MapCell>(width * height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var terrain = new TerrainType(terrainIds[(int)(rng.NextDouble() * terrainIds.Length)]);
                var biome = biomeIds.Length > 0
                    ? new BiomeType(biomeIds[(int)(rng.NextDouble() * biomeIds.Length)])
                    : default;
                int altitude = relief is null
                    ? (int)(rng.NextDouble() * 10)
                    : relief.BaseAltitude + (int)(rng.NextDouble() * (relief.ReliefSteps + 1));
                _ = rng.NextDouble(); // o sorteio da água de antes (10% por célula) segue consumido: os sorteios seguintes não se deslocam
                bool hasWater = water[y * width + x];

                var resources = resourceIds.Length > 0 && rng.NextDouble() < 0.3
                    ? new ResourceType[] { new(resourceIds[(int)(rng.NextDouble() * resourceIds.Length)]) }
                    : Array.Empty<ResourceType>();

                cells.Add(new MapCell(
                    new CellCoord(x, y), terrain, biome, altitude, hasWater, resources,
                    MapCell.DeriveBase(biome, altitude)));
            }
        }

        var regions = RegionGrid.Partition(width, height, regionSize);

        return WorldMap.Create(width, height, seed, catalog, cost, cells, regions, settlements);
    }

    /// <summary>Células que o relevo contínuo aceita (o índice cabe em 24 bits na fila da drenagem).</summary>
    public const int MaxReliefCells = 1 << 24;

    /// <summary>#308 (ADR-0072): o mapa com relevo contínuo e subsolo. Terreno e bioma saem do declive, da altura, da umidade e da
    /// temperatura (a tabela <see cref="ReliefRules.Covers"/>); a água, da drenagem; o recurso da célula, da cobertura e do que aflora do
    /// subsolo. As regras já vêm validadas (<see cref="ReliefRules.Validate"/>).</summary>
    public static Result<WorldMap> GenerateRelief(
        ulong seed, int width, int height, int regionSize, GeographyCatalog catalog, CostWeights cost,
        IReadOnlyList<SettlementAnchor> settlements, ReliefRules rules, GeologySite site, IReadOnlyList<CellCoord>? dryAnchors = null)
    {
        if (width <= 0 || height <= 0) return Result<WorldMap>.Fail($"Width/Height: dimensões devem ser positivas ({width}x{height})");
        if ((long)width * height > MaxReliefCells) return Result<WorldMap>.Fail($"Width/Height: o relevo aceita até {MaxReliefCells} células ({width}x{height})");
        var anchors = settlements.Select(s => s.Cell).Concat(dryAnchors ?? []).Distinct().ToList();
        var geology = new MapGeology(new ReliefSpec(rules, site, seed, width, height, anchors, ReliefSpec.CurrentGenerator));

        var gathered = rules.Covers.Select(c => (c.ResourceIds ?? []).Select(id => new ResourceType(id)).ToArray()).ToArray();
        int? stone = rules.Subsoil?.StoneResourceId;
        var cells = new List<MapCell>(width * height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var coord = new CellCoord(x, y);
                int index = geology.CoverIndexOf(coord);
                var cover = rules.Covers[index];
                bool water = geology.IsWater(coord);
                IReadOnlyList<ResourceType> resources = water ? [] : gathered[index];
                if (stone is { } stoneId && geology.HasBareRock(coord)) resources = [.. resources, new ResourceType(stoneId)];
                if (geology.Outcrops(coord)) resources = [.. resources, new ResourceType(geology.VeinAt(coord)!.Value.Ore.ResourceId)];
                int altitude = (int)Math.Round(geology.ElevationM(coord) / rules.AltitudeStepM, MidpointRounding.AwayFromZero);
                cells.Add(MapCell.WithDerivedTemperature(coord, new TerrainType(cover.Terrain), new BiomeType(cover.Biome), altitude, water, resources));
            }
        return WorldMap.Create(width, height, seed, catalog, cost, cells, RegionGrid.Partition(width, height, regionSize), settlements, geology);
    }
}

/// <summary>#310: relevo do lugar do mapa local, herdado da tectônica do planeta: altitude da base (degraus; cada degrau esfria
/// 1 °C a base da célula) e amplitude do relevo local (degraus, 0 a 9).</summary>
public sealed record MapRelief(int BaseAltitude, int ReliefSteps);
