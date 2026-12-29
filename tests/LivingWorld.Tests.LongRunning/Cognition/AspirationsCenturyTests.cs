using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.LongRunning.Behavior;

namespace LivingWorld.Tests.LongRunning.Cognition;

/// <summary>#148: a vila de código com as aspirações dos mundos do menu. O século (20 seeds × 100 anos, cerca de 15 min em 4 núcleos livres) roda pelo nome: suíte <c>mind-century</c> do
/// <c>ci.yml</c>, ou <c>LW_MIND_CENTURY=aspirations bash scripts/verify.sh --nightly --only mind-century</c>. A noite roda os primeiros dez anos de quatro delas. As
/// variáveis do controle e dos números: <see cref="VillageSpan"/>.</summary>
[Trait("Category", "Heavy")]
public class AspirationsCenturyTests
{
    private static WorldState WithTheRule(ulong seed) => ScenarioRunner.Create(seed, needsRules: LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.ApplyTo(ScenarioRunner.DefaultNeedsRules)).World;

    [Fact]
    [Trait("Baseline", "MindCentury")]
    public void No_village_dies_out_in_a_century() => VillageSpan.Holds(VillageSpan.Run(20, 100, WithTheRule));

    /// <summary>Em dez anos a vila quer coisas da vida e consegue parte delas. Sem a regra ninguém quer nada.</summary>
    [Fact]
    public void The_first_ten_years_hold_with_the_rule_at_work()
    {
        var spans = VillageSpan.Run(4, 10, WithTheRule);
        VillageSpan.Holds(spans);
        Assert.All(spans, s => Assert.True(s.Wishes > 0 && s.Achieved > 0, $"{s}"));
    }
}
