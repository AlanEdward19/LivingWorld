using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#147: a vila de código com as seis necessidades dos mundos do menu. O século (20 seeds × 100 anos, cerca de 15 min em 4 núcleos livres) roda pelo nome: suíte <c>mind-century</c> do
/// <c>ci.yml</c>, ou <c>LW_MIND_CENTURY=needs bash scripts/verify.sh --nightly --only mind-century</c>. A noite roda os primeiros dez anos de quatro delas. As
/// variáveis do controle e dos números: <see cref="VillageSpan"/>.</summary>
[Trait("Category", "Heavy")]
public class NeedsCenturyTests
{
    private static WorldState WithTheRule(ulong seed) => ScenarioRunner.Create(seed, needsRules: LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules)).World;

    [Fact]
    [Trait("Baseline", "MindCentury")]
    public void No_village_dies_out_in_a_century() => VillageSpan.Holds(VillageSpan.Run(20, 100, WithTheRule));

    /// <summary>Dez anos depois todo adulto ainda sente as necessidades, e a vida as enche: nem no chão, nem cheias. Sem a regra ninguém as tem.</summary>
    [Fact]
    public void The_first_ten_years_hold_with_the_rule_at_work()
    {
        var spans = VillageSpan.Run(4, 10, WithTheRule);
        VillageSpan.Holds(spans);
        Assert.All(spans, s =>
        {
            var adults = s.World.AliveNpcIndex.Alive.Where(n => n.AgeYears(s.World.CurrentDate) >= 18).ToList();
            Assert.All(adults, n => Assert.NotNull(n.InnerNeeds));
            Assert.InRange(adults.Average(n => n.InnerNeeds!.Levels().ToArray().Average()) / 1000, 20, 95);
        });
    }
}
