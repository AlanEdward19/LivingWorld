using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#156: milissegundos e bytes alocados por gravação de snapshot (completa e com diff) presos a uma catraca, a 1.000
/// NPCs em todo gate com fase quieta e a 5.000 na noite. O trabalho determinístico dos 1.000 está no Unit.</summary>
[Collection(ScalePerformanceCollection.Name)]
public class SnapshotCostRatchetTimingTests
{
    [Fact]
    [Trait("Category", "Timing")]
    public void Time_and_allocation_of_a_write_at_one_thousand_stay_on_the_ratchet() =>
        SnapshotCostRatchet.AssertClock(ScaleScenarioFixture.PopulationSmall);

    /// <summary>#947: a codificação feita com o mundo parado dá a mesma soma, e só a régua da espera a vê.</summary>
    [Fact]
    [Trait("Category", "Timing")]
    public void Encoding_with_the_world_stopped_fails_only_the_clock_of_the_wait()
    {
        var (world, snapshotBase) = SnapshotCostRatchet.Prepare(ScaleScenarioFixture.PopulationSmall);
        var usual = SnapshotCostRatchet.MeasureClock(world, snapshotBase).Full;
        var moved = SnapshotCostRatchet.MeasureClock(world, snapshotBase, encodeWhileFrozen: true).Full;
        Assert.Contains("relógio parado", Assert.Single(SnapshotCostRatchet.ClockVerdict("completa", moved, usual)));
    }

    [Fact]
    [Trait("Category", "Heavy")]
    [Trait("Category", "Timing")]
    public void Time_and_allocation_of_a_write_at_five_thousand_stay_on_the_ratchet() =>
        SnapshotCostRatchet.AssertClock(ScaleScenarioFixture.PopulationLarge);

    [Fact]
    [Trait("Category", "Heavy")]
    public void The_work_of_a_write_at_five_thousand_stays_on_the_ratchet() =>
        SnapshotCostRatchet.AssertWork(ScaleScenarioFixture.PopulationLarge);

    [Fact]
    [Trait("Category", "Heavy")]
    [Trait("Category", "Measure")]
    public void Record_snapshot_cost_when_explicitly_requested()
    {
        string? asked = Environment.GetEnvironmentVariable(SnapshotCostRatchet.RecordVariable);
        if (asked is not ("1" or "wait")) return;
        SnapshotCostRatchet.Record(asked == "wait", ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge);
    }
}
