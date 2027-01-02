using LivingWorld.Domain.Population.Skills;

namespace LivingWorld.Tests.Unit.Population.Skills;

/// <summary>Fase 6, task 4 (SKILL-01, SKILL-12) + Fase 13, T11b: habilidades de um <c>Npc</c>,
/// imutáveis, clampadas em <c>[0,cap]</c>, id aberto (não mais enum fechado de 13 valores) — uma
/// habilidade nunca ganhada vale 0, sem precisar de lista prévia de ids conhecidos.</summary>
public class SkillSetTests
{
    [Fact]
    public void Reading_a_view_before_or_after_growth_never_aliases_the_overflow()
    {
        var two = SkillSet.Empty.WithGains([(new(5), 7), (new(3), 1)], 100);
        var view = two.Values;
        var three = two.WithGain(new(4), 22, 100);
        var beforeView = three.WithGain(new(4), -2, 100);
        Assert.Equal([7d, 1, 22], three.Values.Values);
        var afterView = three.WithGain(new(4), -5, 100);
        Assert.Equal([7d, 1], view.Values);
        Assert.Equal(20, beforeView.Best());
        Assert.Equal(17, afterView.Best());
        Assert.Equal(22, three.Best());
    }

    [Fact]
    public void Batch_crossing_inline_capacity_preserves_order_and_previous_views()
    {
        var original = new SkillSet(new Dictionary<int, double> { [9] = 10, [2] = 5, [7] = 8, [3] = 2 });
        var five = original.WithGains([(new(9), 1), (new(8), 4)], 100);
        var saved = five.Values;
        var six = five.WithGains([(new(8), 3), (new(1), 11), (new(9), -8)], 100);

        Assert.Equal([9, 2, 7, 3, 8, 1], six.Values.Keys);
        Assert.Equal([3d, 5, 8, 2, 7, 11], six.Values.Values);
        Assert.Equal([11d, 5, 8, 2, 4], saved.Values);
        Assert.Equal(11, six.Best());
        Assert.Equal(10, original.Get(new(9)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(41)]
    [InlineData(999)]
    public void Empty_returns_zero_for_any_skill_id(int id)
    {
        Assert.Equal(0.0, SkillSet.Empty.Get(new SkillType(id)));
    }

    [Fact]
    public void WithGain_increases_only_the_targeted_skill_others_unchanged()
    {
        var set = SkillSet.Empty
            .WithGain(new SkillType(0), 10.0, cap: 100.0)
            .WithGain(new SkillType(7), 10.0, cap: 100.0);

        var afterGain = set.WithGain(new SkillType(7), 5.0, cap: 100.0);

        Assert.Equal(15.0, afterGain.Get(new SkillType(7)));
        Assert.Equal(10.0, afterGain.Get(new SkillType(0)));
    }

    [Fact]
    public void WithGain_never_exceeds_cap_gain_at_cap_is_absorbed()
    {
        var set = SkillSet.Empty.WithGain(new SkillType(12), 100.0, cap: 100.0);

        var afterGain = set.WithGain(new SkillType(12), 50.0, cap: 100.0);

        Assert.Equal(100.0, afterGain.Get(new SkillType(12)));
    }

    [Fact]
    public void WithGain_never_goes_below_zero_with_negative_delta()
    {
        var set = SkillSet.Empty.WithGain(new SkillType(5), 1.0, cap: 100.0);

        var afterLoss = set.WithGain(new SkillType(5), -10.0, cap: 100.0);

        Assert.Equal(0.0, afterLoss.Get(new SkillType(5)));
    }

    [Fact]
    public void WithGain_returns_a_new_instance_original_is_unmodified()
    {
        var set = SkillSet.Empty;

        var afterGain = set.WithGain(new SkillType(10), 3.0, cap: 100.0);

        Assert.Equal(0.0, set.Get(new SkillType(10)));
        Assert.Equal(3.0, afterGain.Get(new SkillType(10)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(500)]
    public void Get_and_WithGain_round_trip_for_any_skill_id(int id)
    {
        var set = SkillSet.Empty;

        var afterGain = set.WithGain(new SkillType(id), 7.0, cap: 100.0);

        Assert.Equal(7.0, afterGain.Get(new SkillType(id)));
    }

    /// <summary>#525 (custo): os valores em vetores seguem o dicionário de antes: a ordem em que cada habilidade entrou (a do gravado), e o ganho de um não toca o de outro.</summary>
    [Fact]
    public void Gains_keep_the_order_of_a_dictionary_and_never_touch_the_original()
    {
        var expected = new Dictionary<int, double>();
        var skills = SkillSet.Empty;
        foreach (var (id, delta) in new[] { (7, 3.0), (2, 1.5), (7, 2.0), (5, 120.0), (2, -9.0), (9, 0.0) })
        {
            var before = skills;
            var frozen = before.Values.ToList();
            skills = skills.WithGain(new SkillType(id), delta, 100);
            expected[id] = Math.Clamp(expected.GetValueOrDefault(id) + delta, 0, 100);
            Assert.Equal(expected.ToList(), skills.Values.ToList());
            Assert.Equal(frozen, before.Values.ToList());
        }

        string recorded = System.Text.Json.JsonSerializer.Serialize(expected);
        Assert.Equal(recorded, System.Text.Json.JsonSerializer.Serialize(skills.Values));
        var reopened = new SkillSet(System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, double>>(recorded)!);
        Assert.Equal(skills.WithGains([(new SkillType(2), 4), (new SkillType(1), 1)], 100).Values.ToList(),
            reopened.WithGains([(new SkillType(2), 4), (new SkillType(1), 1)], 100).Values.ToList());
        Assert.False(skills.Values.ContainsKey(1));
        Assert.Throws<KeyNotFoundException>(() => skills.Values[1]);
    }
}
