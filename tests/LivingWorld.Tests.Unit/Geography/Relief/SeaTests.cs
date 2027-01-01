using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#1427: o mar no pé do vale: praia onde o vale chega, costão onde a serra chega, fundo que desce, e água que não se bebe.</summary>
public class SeaTests
{
    private static readonly ReliefRules Coast = ReliefMapTests.Rules with
    {
        Sea = new() { DistanceM = 70, Islets = [new() { AlongM = 30, OffshoreM = 45, RadiusM = 12, HeightM = 5 }] },
        Covers = [new() { Terrain = 2, Biome = 1, MaxSeaDistanceM = 15, MaxSlope = 0.4 }, .. ReliefMapTests.Rules.Covers],
    };

    private static readonly Lazy<WorldMap> Shared = new(() => ReliefMapTests.Generate(1, Coast));

    private static IEnumerable<CellCoord> Cells(WorldMap map) => map.Cells.Select(c => c.Coord);

    [Theory, InlineData(1), InlineData(2), InlineData(7)]
    public void The_valley_ends_in_a_beach_one_can_walk_to(ulong seed)
    {
        var map = seed == 1 ? Shared.Value : ReliefMapTests.Generate(seed, Coast);
        var g = map.Geology!;
        var home = map.Settlements[0].Cell;
        int sea = Cells(map).Count(g.IsSea);
        Assert.InRange(sea, map.Cells.Count / 20, map.Cells.Count / 2);

        // areia seca, quase plana, na beira, a que se chega a pé da vila
        var beach = Cells(map).Where(c => !g.IsWater(c) && g.SeaDistanceM(c) <= 6 && map.CellAt(c).Terrain.Id == 2).ToList();
        Assert.True(beach.Count > 20, $"praia de {beach.Count} células");
        Assert.Contains(beach, c => MapPathfinder.ShortestCost(map, home, c).IsSuccess);
        Assert.All(beach, c => Assert.InRange(g.HeightM(c) - g.SeaLevelM, 0, 6));
    }

    [Fact]
    public void The_bottom_goes_down_away_from_the_shore()
    {
        var g = Shared.Value.Geology!;
        var depth = Cells(Shared.Value).Where(g.IsSea).Select(c => g.SeaLevelM - g.HeightM(c)).ToList();
        Assert.All(depth, d => Assert.True(d > 0));
        Assert.Contains(depth, d => d < 0.6);
        Assert.Contains(depth, d => d > 3);
    }

    [Fact]
    public void Salt_water_is_not_a_place_to_drink()
    {
        var map = Shared.Value;
        var shore = Cells(map).First(map.Geology!.IsSea);
        Assert.True(map.CellAt(shore).HasWater);
        Assert.False(map.IsFresh(map.CellAt(shore)));
        var source = WaterLogistics.NearestSource(map, shore);
        Assert.True(source.IsSuccess);
        Assert.False(map.Geology!.IsSea(source.Value));
    }

    [Fact]
    public void Without_the_block_nothing_changes()
    {
        var plain = ReliefMapTests.MapOf(0).Geology!;
        Assert.False(plain.HasSea);
        Assert.False(plain.IsSea(new CellCoord(3, 3)));
        Assert.Equal(double.PositiveInfinity, plain.SeaDistanceM(new CellCoord(3, 3)));
        Assert.DoesNotContain("Sea", System.Text.Json.JsonSerializer.Serialize(ReliefMapTests.Rules));
    }

    [Fact]
    public void Same_seed_same_coast() => Assert.Equal(ReliefMapTests.Generate(1, Coast).Geology!.ContentHash(), Shared.Value.Geology!.ContentHash());

    [Fact]
    public void A_bad_field_is_named()
    {
        Assert.Contains("Sea.BeachSlope", ReliefRules.Validate(Coast with { Sea = Coast.Sea! with { BeachSlope = 9 } }, ReliefMapTests.Catalog));
        Assert.Contains("MaxSeaDistanceM", ReliefRules.Validate(Coast with { Sea = null }, ReliefMapTests.Catalog));
    }
}
