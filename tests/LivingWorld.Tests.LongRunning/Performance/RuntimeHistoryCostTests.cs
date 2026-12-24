using System.Diagnostics;
using LivingWorld.Domain.History;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Timing")] // assert de tempo de relógio: fase quieta do verify.sh
public class RuntimeHistoryCostTests(ITestOutputHelper output)
{
    /// <summary>#158: as duas pontas andam alternadas, hora a hora, e cada hora conta pelo menor tempo das rodadas. A mesma hora faz sempre o mesmo
    /// trabalho (o mundo é determinístico) e o ruído só soma, então o menor é o mais perto do custo; uma pausa da máquina estraga uma hora de uma rodada, não a rodada
    /// inteira. Antes o menor era o da rodada, com as pontas a segundos uma da outra: a mediana de 5 já tinha dado 1,034 a 1,04 sem mudança de código. Limite: os mesmos 3%.</summary>
    [Fact]
    [Trait("Category", "Measure")]
    public void Enabled_history_costs_at_most_three_percent_more_per_npc_tick()
    {
        const int rounds = 9, ticks = 720;
        HistoryRules[] arms = [HistoryRules.Disabled, HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }];
        double[] micros = InterleavedMicros(rounds, ticks, arms);
        string measurement = FormattableString.Invariant($"disabled={micros[0]:F6} enabled={micros[1]:F6} ratio={micros[1] / micros[0]:F6}; JIT: {SystemCostRatchet.JitMode}");
        output.WriteLine(measurement);
        if (Environment.GetEnvironmentVariable("LW_HISTORY_COST_OUT") is { } path) File.WriteAllText(path, measurement);
        Assert.True(micros[1] / micros[0] <= 1.03, $"history CPU ratio {micros[1] / micros[0]:F4} exceeds 1.03");
    }

    private static double[] InterleavedMicros(int rounds, int ticks, HistoryRules[] arms)
    {
        long[][] best = [.. arms.Select(_ => Enumerable.Repeat(long.MaxValue, ticks).ToArray())];
        var npcTicks = new long[arms.Length];
        for (int round = -1; round < rounds; round++) // a primeira aquece o JIT e não conta
        {
            var worlds = arms.Select(rules => ScaleScenarioFixture.CreateWorld(42, 1000, rules)).ToArray();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Array.Clear(npcTicks);
            for (int tick = 0; tick < ticks; tick++)
                for (int k = 0; k < arms.Length; k++)
                {
                    int arm = (tick + k + round + 1) % arms.Length; // quem vai primeiro se alterna
                    var (world, clock) = worlds[arm];
                    npcTicks[arm] += world.AliveNpcIndex.Alive.Count;
                    long started = Stopwatch.GetTimestamp();
                    clock.Tick(world);
                    long spent = Stopwatch.GetTimestamp() - started;
                    if (round >= 0) best[arm][tick] = Math.Min(best[arm][tick], spent);
                }

            Assert.NotEmpty(worlds[1].World.Facts);
        }

        return [.. best.Select((b, arm) => b.Sum() * 1e6 / Stopwatch.Frequency / npcTicks[arm])];
    }
}
