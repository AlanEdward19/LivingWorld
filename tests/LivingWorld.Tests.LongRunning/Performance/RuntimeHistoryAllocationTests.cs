using LivingWorld.Domain.History;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#832: o <see cref="RuntimeHistoryCostTests"/> guarda o menor tempo de cada hora, e com isso perde a pausa da coleta, que cai cada vez numa hora. O que
/// a provoca não tem ruído: os bytes alocados. Aqui o histórico ligado paga por eles, contra o mesmo mundo com ele desligado.</summary>
[Collection(ScalePerformanceCollection.Name)]
public class RuntimeHistoryAllocationTests(ITestOutputHelper output)
{
    private const int Ticks = 720;

    /// <summary>O medido em 31/12/2026, 1,092 (36,99 contra 40,39 bytes por pessoa-hora), mais os 2% de folga de alocação do projeto. Só desce.</summary>
    private const double Ceiling = 1.081;

    private sealed record Month(double BytesPerNpcTick, double PauseMicrosPerNpcTick, int Collections);

    private static Month Run(HistoryRules rules, int leakPerTick = 0)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 1000, rules);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long npcTicks = 0, bytes = GC.GetAllocatedBytesForCurrentThread();
        var pause = GC.GetTotalPauseDuration();
        int collections = GC.CollectionCount(0);
        for (int tick = 0; tick < Ticks; tick++)
        {
            npcTicks += world.AliveNpcIndex.Alive.Count;
            clock.Tick(world);
            if (leakPerTick > 0) GC.KeepAlive(new byte[leakPerTick]);
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        return new((double)bytes / npcTicks, (GC.GetTotalPauseDuration() - pause).TotalMicroseconds / npcTicks, GC.CollectionCount(0) - collections);
    }

    private static readonly HistoryRules On = HistoryRules.Default with { SkeletonSignificanceThreshold = 0.3 }; // o mesmo limiar do teste de tempo: 294 fatos ou mais no mês

    [Fact]
    public void Enabled_history_allocates_no_more_than_measured_and_a_leak_is_caught()
    {
        Run(HistoryRules.Disabled); // aquece o código
        Month off = Run(HistoryRules.Disabled), on = Run(On);
        double ratio = on.BytesPerNpcTick / off.BytesPerNpcTick;
        output.WriteLine(FormattableString.Invariant($"desligado {off} ligado {on} razão {ratio:F4}"));
        if (Environment.GetEnvironmentVariable("LW_HISTORY_COST_OUT") is { } path) File.AppendAllText(path, FormattableString.Invariant($"{off}\n{on}\n{ratio:F4}\n"));
        Assert.True(ratio <= Ceiling, $"o histórico ligado aloca {ratio:F4} do que aloca desligado, teto {Ceiling}");

        // Par de mutação: o histórico passa a alocar 4% do mês desligado a mais.
        int leak = (int)(off.BytesPerNpcTick * 1000 * 0.04);
        Assert.True(Run(On, leak).BytesPerNpcTick / off.BytesPerNpcTick > Ceiling, "um histórico que aloca mais que o teto passaria");
    }
}
