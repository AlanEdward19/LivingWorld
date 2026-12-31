using System.Diagnostics;
using LivingWorld.Domain.History;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Timing")] // assert de tempo de relógio: fase quieta do verify.sh
public class RuntimeHistoryCostTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measure")]
    public void Enabled_history_costs_at_most_three_percent_more_per_npc_tick()
    {
        // Best-of-N, not median: on shared CI runners noise only ever adds time (another tenant, GC, thermal), so the
        // fastest sample of each arm is the closest to its true cost.
        // #583: the two worlds advance hour by hour side by side, and the minimum is taken for each hour. Same seed, same
        // work in each hour; the neighbour's noise falls on both. Measured this way a world against itself gives 0.996 to
        // 1.006; whole months one after the other gave 1.00 to 1.10 on the same code.
        const int rounds = 9, ticks = 720;
        // #583: at 0.4 a month of this world records nothing. The 294 facts it used to record were 200 starvations and 94
        // deaths of animals weighed as people's, which #1026 fixed. At 0.3 the same 294 are back, plus 63 of people.
        const double threshold = 0.3;
        long[][] best = [Enumerable.Repeat(long.MaxValue, ticks).ToArray(), Enumerable.Repeat(long.MaxValue, ticks).ToArray()];
        long[] npcTicks = new long[2];
        for (int round = -1; round < rounds; round++)
        {
            var arms = new[] { HistoryRules.Disabled, HistoryRules.Default with { SkeletonSignificanceThreshold = threshold } }
                .Select(rules => ScaleScenarioFixture.CreateWorld(42, 1000, rules)).ToArray();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Array.Clear(npcTicks);
            for (int tick = 0; tick < ticks; tick++)
                for (int turn = 0; turn < 2; turn++)
                {
                    int arm = (round + 1 + tick + turn) % 2; // alternate who goes first
                    var (world, clock) = arms[arm];
                    npcTicks[arm] += world.AliveNpcIndex.Alive.Count;
                    long start = Stopwatch.GetTimestamp();
                    clock.Tick(world);
                    long spent = Stopwatch.GetTimestamp() - start;
                    if (round >= 0) best[arm][tick] = Math.Min(best[arm][tick], spent);
                }
            Assert.InRange(arms[1].World.Facts.Count, 294, int.MaxValue); // no fewer facts than when the ceiling was set
            Assert.Contains(arms[1].World.Facts, f => f.Participants.Count > 0); // and somebody to talk about
        }
        double before = Stopwatch.GetElapsedTime(0, best[0].Sum()).TotalMicroseconds / npcTicks[0];
        double after = Stopwatch.GetElapsedTime(0, best[1].Sum()).TotalMicroseconds / npcTicks[1];
        string measurement = $"disabled={before:F6} enabled={after:F6} ratio={after / before:F6}";
        output.WriteLine(measurement);
        if (Environment.GetEnvironmentVariable("LW_HISTORY_COST_OUT") is { } path) File.WriteAllText(path, measurement);
        Assert.True(after / before <= 1.03, $"history CPU ratio {after / before:F4} exceeds 1.03");
    }
}
