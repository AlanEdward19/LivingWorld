using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308: o subsolo em camadas e o minério onde a geologia diz.</summary>
public class SubsoilTests
{
    private const int Side = ReliefMapTests.Side;
    private static IEnumerable<CellCoord> Cells() => Enumerable.Range(0, Side * Side).Select(i => new CellCoord(i % Side, i / Side));

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Fault_ore_concentrates_near_the_fault(int index)
    {
        var g = ReliefMapTests.MapOf(index).Geology!;
        double Share(Func<double, bool> zone)
        {
            var cells = Cells().Where(c => zone(g.FaultProximity(c))).ToList();
            return cells.Count(c => g.VeinAt(c)?.Ore.ResourceId == 1) / (double)cells.Count;
        }
        double near = Share(p => p > 0.6), far = Share(p => p < 0.2);
        Assert.True(near > 0.1, $"há veio na falha ({near:P1})");
        Assert.True(near > 10 * far, $"perto {near:P1}, longe {far:P1}");
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Intrusion_ore_hugs_the_granite_contact(int index)
    {
        var g = ReliefMapTests.MapOf(index).Geology!;
        const int reach = 14;
        int close = 0, all = 0;
        foreach (var c in Cells().Where(c => g.VeinAt(c)?.Ore.ResourceId == 2))
        {
            all++;
            bool here = g.RockAt(c, 5) == RockKind.Granite, found = false;
            for (int k = 1; k <= reach && !found; k++)
                foreach (var (dx, dy) in new[] { (k, 0), (-k, 0), (0, k), (0, -k) })
                {
                    var other = new CellCoord(c.X + dx, c.Y + dy);
                    if (g.IndexOf(other) >= 0 && g.RockAt(other, 5) == RockKind.Granite != here) { found = true; break; }
                }
            if (found) close++;
        }
        Assert.True(all > 50, $"há veio de contato ({all})");
        Assert.True(close > 0.9 * all, $"{close} de {all} junto do contato");
    }

    [Fact]
    public void Ore_only_sits_in_the_rocks_its_rule_allows_and_seams_need_sediment()
    {
        var hosts = ReliefMapTests.Rules.Subsoil!.Ores[1].Hosts;
        var g = ReliefMapTests.MapOf(0).Geology!;
        foreach (var c in Cells())
            if (g.VeinAt(c) is { Ore.ResourceId: 2 } vein)
                Assert.Contains(g.RockAt(c, Math.Max(vein.DepthM, g.SoilDepthM(c))), hosts);
        Assert.Contains(Cells(), c => g.VeinAt(c)?.Ore.ResourceId == 3);
        var igneous = ReliefMapTests.Generate(1, site: new GeologySite(300, 1, RockType.Igneous, true)).Geology!;
        Assert.DoesNotContain(Cells(), c => igneous.VeinAt(c)?.Ore.ResourceId == 3);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Soil_is_deep_and_fertile_in_the_valley_and_thin_on_the_slope(int index)
    {
        var g = ReliefMapTests.MapOf(index).Geology!;
        var valley = Cells().Where(c => g.Slope(c) < 0.08 && !g.IsWater(c)).ToList();
        var steep = Cells().Where(c => g.Slope(c) > 0.7).ToList();
        Assert.True(valley.Average(g.SoilDepthM) > 3 * steep.Average(g.SoilDepthM));
        Assert.True(valley.Average(g.Fertility) > 1.8 * steep.Average(g.Fertility));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void Caves_open_in_limestone_with_a_roof_and_a_mouth(int index)
    {
        var g = ReliefMapTests.MapOf(index).Geology!;
        int hollow = 0;
        foreach (var c in Cells())
        {
            if (g.CaveAt(c) is not { } cave) continue;
            hollow++;
            Assert.True(g.HeightM(c) > cave.CeilingM, "há teto sobre o salão");
            Assert.Equal(RockKind.Limestone, g.RockAt(c, g.HeightM(c) - cave.FloorM - 1));
        }
        Assert.True(hollow > 100, $"{hollow} células ocas");
        Assert.NotEmpty(g.CaveMouths);
        Assert.All(g.CaveMouths, m => Assert.True(g.HeightM(m) - g.CaveAt(m)!.Value.CeilingM < 2.6, "a boca corta a encosta"));
    }

    [Fact]
    public void Column_is_contiguous_from_the_soil_down_and_shows_the_vein()
    {
        var g = ReliefMapTests.MapOf(0).Geology!;
        var cell = Cells().First(c => g.VeinAt(c) is { DepthM: > 3 } && g.SoilDepthM(c) > 0.5);
        var column = g.Column(cell);
        Assert.Equal("soil", column[0].Kind);
        for (int i = 1; i < column.Count; i++) Assert.Equal(column[i - 1].BottomM, column[i].TopM, 6);
        var ore = Assert.Single(column, l => l.Kind == "ore");
        Assert.Equal(g.VeinAt(cell)!.Value.Ore.ResourceId, ore.ResourceId);
        Assert.InRange(ore.TopM - g.VeinAt(cell)!.Value.DepthM, -0.25, 0.25);
    }

    [Fact]
    public void Surface_resources_are_the_outcrops_the_bare_rock_and_the_cover()
    {
        var map = ReliefMapTests.MapOf(0);
        var g = map.Geology!;
        foreach (var cell in map.Cells)
        {
            var ids = cell.Resources.Select(r => r.Id).ToHashSet();
            Assert.Equal(g.HasBareRock(cell.Coord), ids.Contains(4));
            Assert.Equal(g.Outcrops(cell.Coord), ids.Overlaps([1, 2, 3]));
        }
        Assert.Contains(map.Cells, c => c.Resources.Any(r => r.Id == 1));
    }
}
