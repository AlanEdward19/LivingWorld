using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#152: a fração de despertares sem efeito do sensor de escala (1.000 NPCs, 1 mês-sim) presa a uma catraca no gate.
/// Determinística, então não é <c>Category=Timing</c>; os 5.000 ficam no LongRunning (Heavy).</summary>
public class WakeEffectRatchetTests
{
    /// <summary>Despertares à toa com as três ligadas (1.000 pessoas, semente 42).</summary>
    private const double AllTogether = 0.0415;

    [Fact]
    public void The_fraction_of_wakes_without_effect_stays_on_the_ratchet_at_one_thousand() =>
        WakeEffectRatchet.AssertWithinRatchet(ScaleScenarioFixture.PopulationSmall);

    /// <summary>#147: as seis necessidades dos mundos do menu são acertadas nos despertares que a pessoa já teria. À toa ninguém acorda mais do que o registrado; no total sobe
    /// 0,7% (seeds 42 a 49), porque quem sente falta de algo sai mais de casa e cada chegada é uma decisão. O teto aqui é 1% sobre o mesmo mundo sem elas.</summary>
    [Fact]
    public void The_needs_of_the_menu_worlds_wake_nobody_for_nothing()
    {
        const int people = ScaleScenarioFixture.PopulationSmall;
        var without = WakeEffectRatchet.Count(people);
        var with = WakeEffectRatchet.Count(people, DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules));
        Assert.True(with.WithoutEffect <= WakeEffectRatchet.Recorded(people), $"{with.WithoutEffect:P2} à toa contra {WakeEffectRatchet.Recorded(people):P2}");
        Assert.True(with.PerTick <= without.PerTick * 1.01, $"{with.PerTick:F1} despertares por tick contra {without.PerTick:F1}");
    }

    /// <summary>#147, #148 e #149 juntas, como nos mundos do menu: necessidades, vontades, a cama com o sol e a rotina do ano. O teto é o que se mediu na semente 42 e a folga da
    /// catraca; o total por tick não passa do da vila de código. O que sobe à toa é de janeiro: o turno curto acaba às 13 h, quem segue no campo por conta acorda na hora da conversa e fica.</summary>
    [Fact]
    public void Needs_wishes_and_the_routine_of_the_year_together_wake_nobody_for_nothing()
    {
        const int people = ScaleScenarioFixture.PopulationSmall;
        var needs = LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.ApplyTo(DefaultNeeds.ApplyTo(ScenarioRunner.DefaultNeedsRules));
        var year = ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) with { Light = ScenarioRunner.DefaultLight } };
        var without = WakeEffectRatchet.Count(people);
        var with = WakeEffectRatchet.Count(people, needs, year);
        Assert.True(with.WithoutEffect <= AllTogether + WakeEffectRatchet.Tolerance, $"{with.WithoutEffect:P2} à toa contra {AllTogether:P2}");
        Assert.True(with.PerTick <= without.PerTick, $"{with.PerTick:F1} despertares por tick contra {without.PerTick:F1}");
    }

    [Fact]
    public void The_ratchet_fails_a_rise_asks_to_re_record_a_drop_and_lets_the_band_pass()
    {
        const double recorded = 0.20;
        Assert.Null(WakeEffectRatchet.Verdict(recorded, recorded));
        Assert.Null(WakeEffectRatchet.Verdict(recorded + WakeEffectRatchet.Tolerance * 0.9, recorded));
        Assert.Null(WakeEffectRatchet.Verdict(recorded - WakeEffectRatchet.Tolerance * 0.9, recorded));

        string? rise = WakeEffectRatchet.Verdict(recorded + WakeEffectRatchet.Tolerance * 1.1, recorded);
        Assert.NotNull(rise);
        Assert.Contains("subiram", rise);

        string? drop = WakeEffectRatchet.Verdict(recorded - WakeEffectRatchet.Tolerance * 1.1, recorded);
        Assert.NotNull(drop);
        Assert.Contains(WakeEffectRatchet.RecordVariable, drop);
    }

    [Fact]
    public void The_baseline_records_the_fraction_for_both_populations()
    {
        foreach (int population in new[] { ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge })
        {
            double recorded = WakeEffectRatchet.Recorded(population);
            Assert.InRange(recorded, 0.01, 0.99);
        }
    }
}
