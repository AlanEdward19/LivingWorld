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
}

/// <summary>#310: relevo do lugar do mapa local, herdado da tectônica do planeta: altitude da base (degraus; cada degrau esfria
/// 1 °C a base da célula) e amplitude do relevo local (degraus, 0 a 9).</summary>
public sealed record MapRelief(int BaseAltitude, int ReliefSteps);
