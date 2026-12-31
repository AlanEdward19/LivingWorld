using LivingWorld.Domain.History;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.History;

/// <summary>Fase 10, T4: <see cref="SignificanceCalculator"/> (HIST-01/HIST-02).</summary>
public class SignificanceCalculatorTests
{
    [Fact]
    public void Compute_returns_same_value_for_same_event_and_world()
    {
        var (world, _) = ScenarioRunner.Create(5, historyRules: HistoryRules.Default);
        var evt = new WorldEvent(10, WorldEventKind.Death, "3");
        double first = SignificanceCalculator.Compute(evt, world, HistoryRules.Default);
        double second = SignificanceCalculator.Compute(evt, world, HistoryRules.Default);
        Assert.Equal(first, second);
    }

    [Fact]
    public void TryRecord_creates_intact_fact_when_significance_meets_threshold()
    {
        var (world, _) = ScenarioRunner.Create(1, historyRules: HistoryRules.Default);
        var evt = new WorldEvent(5, WorldEventKind.Death, "1");

        var result = SignificanceCalculator.TryRecord(evt, world, HistoryRules.Default);

        Assert.True(result.IsSuccess);
        Assert.Equal(evt.Kind, result.Value!.Kind);
        Assert.Equal(evt.Payload, result.Value.Payload);
        Assert.Equal(evt.Tick, result.Value.Tick);
        Assert.True(result.Value.Significance >= HistoryRules.Default.SkeletonSignificanceThreshold);
    }

    [Fact]
    public void TryRecord_collapses_without_writing_when_significance_is_below_threshold()
    {
        var rules = HistoryRules.Create(
            enabled: true,
            skeletonSignificanceThreshold: 0.99,
            canonSizePerCommunity: 10,
            mediumFidelityByType: HistoryRules.Default.MediumFidelityByType,
            operatorProbability: HistoryRules.Default.OperatorProbability,
            importanceWeight: 1,
            transmissibilityWeight: 1,
            recencyWeight: 1).Value!;
        var (world, _) = ScenarioRunner.Create(1, historyRules: rules);
        var evt = new WorldEvent(5, WorldEventKind.CourtshipRejected, "1|2|3");

        var result = SignificanceCalculator.TryRecord(evt, world, rules);

        Assert.False(result.IsSuccess);
        Assert.Equal("collapsed", result.Error);
        Assert.Empty(world.Facts);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Significance_digest_is_identical_across_two_separate_processes()
    {
        var a = RunDigestInSeparateProcess("history-significance-digest", 42, 300);
        var b = RunDigestInSeparateProcess("history-significance-digest", 42, 300);
        Assert.Equal(a, b);
    }

    private static string RunDigestInSeparateProcess(string command, ulong seed, long ticks) =>
        WorkersProcess.RunDigest($"{command} {seed} {ticks}");
}
