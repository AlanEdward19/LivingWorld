using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#149: a vila de código com o calendário e o turno que segue a luz. O século (20 seeds × 100 anos, cerca de 15 min em 4 núcleos livres) roda pelo nome: suíte <c>mind-century</c> do
/// <c>ci.yml</c>, ou <c>LW_MIND_CENTURY=routine bash scripts/verify.sh --nightly --only mind-century</c>. A noite roda os primeiros dez anos de quatro delas. As
/// variáveis do controle e dos números: <see cref="VillageSpan"/>.</summary>
[Trait("Category", "Heavy")]
public class RoutineCenturyTests
{
    private static WorldState WithTheRule(ulong seed) => ScenarioRunner.Create(seed, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) }).World;

    [Fact]
    [Trait("Baseline", "MindCentury")]
    public void No_village_dies_out_in_a_century() => VillageSpan.Holds(VillageSpan.Run(20, 100, WithTheRule));

    /// <summary>O casamento, a morte e o nascimento seguem chamando gente nos dez anos. Sem o calendário ninguém é chamado.</summary>
    [Fact]
    public void The_first_ten_years_hold_with_the_rule_at_work()
    {
        var spans = VillageSpan.Run(4, 10, WithTheRule);
        VillageSpan.Holds(spans);
        Assert.All(spans, s => Assert.True(s.Customs >= 10, $"{s}")); // pelo menos um costume por ano
    }
}
