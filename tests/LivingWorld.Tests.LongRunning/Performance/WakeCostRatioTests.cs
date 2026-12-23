using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#153: o custo por despertar não cresce com a população além do gravado.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Timing")]
public class WakeCostRatioTests
{
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Heavy")] // o mundo de 5.000 leva quase um minuto para nascer
    public void The_cost_of_a_wake_does_not_grow_with_the_population()
    {
        string? failure = WakeCostRatio.Verdict(WakeCostRatio.Measure(), WakeCostRatio.Recorded());
        Assert.True(failure is null, failure);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Measure")]
    public void Record_wake_cost_ratio_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable(WakeCostRatio.RecordVariable) != "1") return;
        WakeCostRatio.Record(WakeCostRatio.Measure());
    }

    /// <summary>Par de mutação: percorrer todos os vivos a cada tick (o conjunto de posições que a decisão montava) para um despertar em cada tantos vivos.</summary>
    [Fact]
    public void A_wake_that_pays_for_everyone_alive_fails_the_ratchet()
    {
        var recorded = WakeCostRatio.Recorded();

        Assert.Null(WakeCostRatio.Verdict(recorded, recorded));
        Assert.NotNull(WakeCostRatio.Verdict(recorded with { MicrosRatio = recorded.MicrosRatio * 1.5 }, recorded));
        Assert.NotNull(WakeCostRatio.Verdict(recorded with { BytesRatio = recorded.BytesRatio * 1.5 }, recorded));
    }
}
