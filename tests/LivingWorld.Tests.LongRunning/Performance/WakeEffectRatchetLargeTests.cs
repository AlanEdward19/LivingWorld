using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#152: a catraca da fração de despertares sem efeito a 5.000 NPCs (a de 1.000 roda no gate, no Unit) e a
/// regravação pedida de propósito. Determinística: não é <c>Category=Timing</c>.</summary>
public class WakeEffectRatchetLargeTests
{
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Heavy")]
    public void The_fraction_of_wakes_without_effect_stays_on_the_ratchet_at_five_thousand() =>
        WakeEffectRatchet.AssertWithinRatchet(ScaleScenarioFixture.PopulationLarge);

    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Measure")]
    public void Record_wake_fraction_baseline_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable(WakeEffectRatchet.RecordVariable) != "1") return;
        WakeEffectRatchet.Record(ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge);
    }
}
