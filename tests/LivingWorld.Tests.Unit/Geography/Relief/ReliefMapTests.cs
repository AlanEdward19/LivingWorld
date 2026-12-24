using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308 (ADR-0072): relevo contínuo do mapa local: serras e vales de verdade, rio que desce, vila no plano, cobertura pelo lugar.</summary>
public class ReliefMapTests
{
    internal static readonly GeographyCatalog Catalog = new(TerrainIds: [1, 2, 3, 4, 5], BiomeIds: [1, 2, 3], ResourceIds: [1, 2, 3, 4, 5]);
    internal static readonly CostWeights Cost = new(1.0, 0.5, new Dictionary<int, double> { [1] = 1.0, [2] = 1.0, [3] = 1.0, [4] = 1.0, [5] = 1.0 });
    internal const int Side = 200;

    internal static readonly ReliefRules Rules = new()
    {
        Covers =
        [
            new() { Terrain = 4, Biome = 1, MinSlope = 0.65 },
            new() { Terrain = 5, Biome = 2, MaxWaterTableM = 0.4, MinMoisture = 0.6 },
            new() { Terrain = 3, Biome = 3, MinHeightM = 8, ResourceIds = [5] },
            new() { Terrain = 1, Biome = 1 },
        ],
        Subsoil = new()
        {
            StoneResourceId = 4,
            Ores =
            [
                new() { ResourceId = 1, Setting = OreSetting.Fault, Abundance = 0.35 },
                new() { ResourceId = 2, Setting = OreSetting.Intrusion, Abundance = 0.35, Hosts = [RockKind.Granite, RockKind.Limestone, RockKind.Shale] },
                new() { ResourceId = 3, Setting = OreSetting.Seam, Abundance = 0.5, MaxDepthM = 15 },
            ],
        },
    };

    internal static WorldMap Generate(ulong seed, ReliefRules? rules = null, int side = Side, GeologySite? site = null) =>
        MapGenerator.GenerateRelief(seed, side, side, 10, Catalog, Cost, [new SettlementAnchor("Vale", new CellCoord(side / 2, side / 2))],
            rules ?? Rules, site ?? GeologySite.Of(rules ?? Rules)).Value!;

    private static readonly Lazy<WorldMap[]> Shared = new(() => [Generate(1), Generate(2), Generate(7)]);
    internal static WorldMap MapOf(int index) => Shared.Value[index];

    /// <summary>Autocorrelação da altura a uma distância: 1 = vizinhos iguais, 0 = sorteio por célula, negativo = serra contra vale.</summary>
    internal static double Autocorrelation(Func<int, int, double> height, int side, int lag)
    {
        double mean = 0, variance = 0, covariance = 0;
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++) mean += height(x, y);
        mean /= side * side;
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++) variance += (height(x, y) - mean) * (height(x, y) - mean);
        variance /= side * side;
        long pairs = 0;
        for (int y = 0; y + lag < side; y++)
            for (int x = 0; x + lag < side; x++)
            {
                double here = height(x, y) - mean;
                covariance += here * (height(x + lag, y) - mean) + here * (height(x, y + lag) - mean);
                pairs += 2;
            }
        return covariance / pairs / variance;
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Relief_forms_continuous_ranges_and_valleys(int index)
    {
        var g = MapOf(index).Geology!;
        double At(int x, int y) => g.HeightM(new CellCoord(x, y));

        Assert.True(Autocorrelation(At, Side, 1) > 0.99, "vizinhas têm quase a mesma altura");
        Assert.True(Autocorrelation(At, Side, 10) > 0.8, "a 15 m ainda é a mesma encosta");
        double low = double.MaxValue, high = double.MinValue;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) { low = Math.Min(low, At(x, y)); high = Math.Max(high, At(x, y)); }
        Assert.InRange(high - low, Rules.ReliefM * 0.6, Rules.ReliefM * 1.4);
    }

    [Fact]
    public void Without_the_block_altitude_is_still_the_old_draw_per_cell()
    {
        var map = MapGenerator.Generate(1, Side, Side, 10, Catalog, Cost, []).Value!;
        Assert.Null(map.Geology);
        Assert.InRange(Autocorrelation((x, y) => map.CellAt(new CellCoord(x, y)).Altitude, Side, 1), -0.05, 0.05);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Water_always_runs_downhill_to_the_edge(int index)
    {
        var map = MapOf(index);
        var g = map.Geology!;
        var wet = map.Cells.Where(c => c.HasWater).Select(c => c.Coord).ToList();
        Assert.NotEmpty(wet);
        foreach (var start in wet)
        {
            var here = start;
            for (int step = 0; ; step++)
            {
                Assert.True(step < Side * Side, "a água não anda em círculo");
                var next = g.DrainsTo(here);
                if (next == here) break;
                if (!g.IsTerrace(next) && !g.IsTerrace(here)) Assert.True(g.HeightM(next) <= g.HeightM(here) + 1e-3, $"{here} -> {next} sobe");
                here = next;
            }
            Assert.True(here.X == 0 || here.Y == 0 || here.X == Side - 1 || here.Y == Side - 1, $"a água de {start} parou em {here}");
        }
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void The_settlement_sits_on_dry_flat_ground_with_water_in_reach(int index)
    {
        var map = MapOf(index);
        var g = map.Geology!;
        var centre = new CellCoord(Side / 2, Side / 2);
        int radius = (int)(Rules.SettlementRadiusM / WorldScale.CellMeters);
        foreach (var cell in map.Cells)
        {
            double dx = cell.Coord.X - centre.X, dy = cell.Coord.Y - centre.Y;
            if (dx * dx + dy * dy > (radius - 2) * (radius - 2)) continue;
            Assert.Equal(0, g.HeightM(cell.Coord), 5);
            Assert.True(map.IsBuildable(cell));
        }
        double nearest = map.Cells.Where(c => c.HasWater).Min(c => Math.Sqrt(Math.Pow(c.Coord.X - centre.X, 2) + Math.Pow(c.Coord.Y - centre.Y, 2)));
        Assert.InRange(nearest, radius - 1, radius * 3);
    }

    [Fact]
    public void Cover_follows_slope_and_water_not_a_draw()
    {
        var map = MapOf(0);
        var g = map.Geology!;
        Assert.All(map.Cells, c => Assert.Equal(g.Slope(c.Coord) >= 0.65f, c.Terrain.Id == 4));
        Assert.True(map.Cells.Select(c => c.Terrain).Distinct().Count() >= 4, "encosta, brejo, mata e campo aparecem");
    }

    [Fact]
    public void Higher_ground_is_colder_and_ridges_are_drier_than_the_valley()
    {
        var map = MapOf(0);
        var g = map.Geology!;
        var ridge = map.Cells.Where(c => g.Fold(c.Coord) > 0.9).Select(c => c.Coord).ToList();
        var valley = map.Cells.Where(c => g.Fold(c.Coord) < 0.1 && !g.IsTerrace(c.Coord)).Select(c => c.Coord).ToList();
        Assert.True(ridge.Average(g.MeanTemperatureC) < valley.Average(g.MeanTemperatureC));
        Assert.True(ridge.Average(g.Moisture) < valley.Average(g.Moisture));
        Assert.True(ridge.Average(g.WaterTableM) > 3 * valley.Average(g.WaterTableM), "o lençol fica fundo embaixo da serra");
    }

    [Fact]
    public void Climbing_costs_more_than_descending_and_flat_ground_is_unchanged()
    {
        var map = MapOf(0);
        var g = map.Geology!;
        var centre = new CellCoord(Side / 2, Side / 2);
        Assert.Equal(1.0, MovementCost.Between(map, centre, centre with { X = centre.X + 1 }), 9);

        var steep = map.Cells.First(c => c.Coord.X + 1 < Side && g.HeightM(c.Coord with { X = c.Coord.X + 1 }) - g.HeightM(c.Coord) > 0.75).Coord;
        var above = steep with { X = steep.X + 1 };
        double climbed = g.HeightM(above) - g.HeightM(steep);
        Assert.Equal(1.0, MovementCost.Between(map, above, steep), 9);
        Assert.Equal(1.0 + climbed / WorldScale.CellMeters * MapGeology.ClimbEffort, MovementCost.Between(map, steep, above), 6);
    }

    [Fact]
    public void Same_seed_gives_the_same_ground_and_another_seed_another()
    {
        Assert.Equal(MapOf(0).Geology!.ContentHash(), Generate(1).Geology!.ContentHash());
        Assert.NotEqual(MapOf(0).Geology!.ContentHash(), MapOf(1).Geology!.ContentHash());
    }

    [Fact]
    public void A_plain_of_the_planet_is_flatter_than_a_range()
    {
        var plain = Generate(1, site: new GeologySite(300, 0.35, RockType.Sedimentary, false)).Geology!;
        var range = MapOf(0).Geology!;
        double Mean(MapGeology g) => Enumerable.Range(0, Side * Side).Average(i => g.Slope(new CellCoord(i % Side, i / Side)));
        Assert.True(Mean(plain) < 0.6 * Mean(range));
    }
}
