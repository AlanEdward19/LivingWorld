using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#152: a fração de despertares sem efeito do sensor de escala (1.000 NPCs, 1 mês-sim) presa a uma catraca no gate.
/// Determinística, então não é <c>Category=Timing</c>; os 5.000 ficam no LongRunning (Heavy).</summary>
public class WakeEffectRatchetTests
{
    [Fact]
    public void The_fraction_of_wakes_without_effect_stays_on_the_ratchet_at_one_thousand() =>
        WakeEffectRatchet.AssertWithinRatchet(ScaleScenarioFixture.PopulationSmall);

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
