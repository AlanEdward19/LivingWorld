using LivingWorld.Domain.Invention;

namespace LivingWorld.Tests.Unit.Naming;

/// <summary>#61: o que separa outra invenção de uma variação, nas duas medidas.</summary>
public class NoveltyRulesTests
{
    private static readonly NoveltyRules Distance = new(), Parts = new() { Measure = NoveltyMeasure.Parts };

    internal static DesignPart Box(short length, short width = 400, short material = 1, short wall = 0, short y = 0) =>
        new(PartShape.Box, length, width, 200, wall, material, 0, JointKind.Fixed, -1, 0, y, 0);

    [Fact]
    public void The_same_parts_in_any_order_do_not_differ()
    {
        DesignPart[] a = [Box(2000), Box(900, material: 2)], b = [Box(900, material: 2, y: 50), Box(2000)];
        Assert.Equal((0, 0), (Distance.Between(a, b), Parts.Between(a, b)));
    }

    [Fact]
    public void A_change_of_size_is_a_small_distance_and_no_different_part()
    {
        DesignPart[] a = [Box(2000)], b = [Box(2200)];
        Assert.InRange(Distance.Between(a, b), 1, 100);
        Assert.Equal(0, Parts.Between(a, b));
    }

    [Theory]
    [InlineData(1, 1)] // trocar uma parte por outra de outro material
    [InlineData(2, 2)]
    public void Swapped_parts_count_once_each(int swapped, int expected)
    {
        DesignPart[] a = [Box(2000), Box(900), Box(500)];
        var b = a.Select((p, i) => i < swapped ? p with { Material = 7 } : p).ToArray();
        Assert.Equal(expected, Parts.Between(a, b));
        Assert.True(Distance.Between(a, b) >= 1000 * swapped / 3);
    }

    [Fact]
    public void An_added_part_counts_once_and_the_measure_is_symmetric()
    {
        DesignPart[] a = [Box(2000)], b = [Box(2100), Box(900, material: 3), Box(300, wall: 20)];
        Assert.Equal(2, Parts.Between(a, b));
        Assert.Equal((Distance.Between(b, a), Parts.Between(b, a)), (Distance.Between(a, b), Parts.Between(a, b)));
        Assert.Equal(1000, Distance.Between([Box(2000)], [Box(2000, material: 9)]));
    }

    [Theory]
    [InlineData(0, 2, "MinDistancePm")]
    [InlineData(1001, 2, "MinDistancePm")]
    [InlineData(300, 0, "MinParts")]
    [InlineData(300, 17, "MinParts")]
    public void A_threshold_out_of_range_is_refused_by_name(int distance, int parts, string field) =>
        Assert.StartsWith(field, new NoveltyRules { MinDistancePm = distance, MinParts = parts }.Validate());
}
