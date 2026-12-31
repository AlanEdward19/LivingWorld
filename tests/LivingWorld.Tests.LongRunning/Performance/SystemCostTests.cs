using System.Diagnostics;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Performance;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#158: o tempo de cada sistema (e o total) a 1.000 e 5.000 NPCs contra o teto gravado, na fase quieta. Reprova com o nome do culpado.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Timing")]
public class SystemCostTests(ITestOutputHelper output)
{
    private const int Population = ScaleScenarioFixture.PopulationSmall, Rounds = 5;

    [Fact]
    public void Each_system_stays_under_its_recorded_time() => AssertUnderTheCeiling(Population, Rounds);

    [Fact]
    [Trait("Category", "Heavy")]
    public void Each_system_stays_under_its_recorded_time_at_five_thousand() => AssertUnderTheCeiling(ScaleScenarioFixture.PopulationLarge, 3);

    private void AssertUnderTheCeiling(int population, int rounds)
    {
        var recorded = SystemCostRatchet.Recorded(population);
        var measured = SystemCostRatchet.Rounds(population, rounds);
        var sample = SystemCostRatchet.Summarize(measured);
        // quem reprova é medido de novo e o veredito sai de todas as rodadas (a regra do client-stress.sh): regressão fica, máquina ruim por um minuto não
        if (SystemCostRatchet.TimeFailures(sample.Systems, recorded).Count > 0)
            sample = SystemCostRatchet.Summarize([.. measured, .. SystemCostRatchet.Rounds(population, rounds)]);
        output.WriteLine($"{sample.MicrosPerNpcTick:F3} µs por NPC-tick; referência {sample.ReferenceMilliseconds:F0} ms; coleta {sample.Collection:F3} × a referência; JIT: {SystemCostRatchet.JitMode}");
        output.WriteLine($"dá para apertar o teto: {string.Join(", ", SystemCostRatchet.TimeGains(sample.Systems, recorded).DefaultIfEmpty("nenhum"))}");
        var failures = SystemCostRatchet.TimeFailures(sample.Systems, recorded);
        Assert.True(failures.Count == 0, SystemCostRatchet.Message(failures));
    }

    /// <summary>O par de mutação: a mesma medida com uma espera de 0,15 ms por hora num sistema barato reprova, e só ele é nomeado.</summary>
    [Fact]
    public void An_artificial_wait_in_one_system_fails_and_names_it()
    {
        const string victim = "resource-process"; // de hora em hora e 0,1% do tick: a espera soma 108 ms no mês
        ISimulationSystem Slow(ISimulationSystem s) => s.Name == victim ? new Waiting(s) : s;
        var before = SystemCostRatchet.Rounds(Population, 3);
        var slowed = SystemCostRatchet.Rounds(Population, 3, Slow);
        var failures = Failures();
        // a mesma regra do teto: o que não saiu como esperado é medido de novo, e o veredito sai de todas as rodadas dos dois lados
        if (!OnlyTheVictim())
        {
            before = [.. before, .. SystemCostRatchet.Rounds(Population, 3)];
            slowed = [.. slowed, .. SystemCostRatchet.Rounds(Population, 3, Slow)];
            failures = Failures();
        }

        Assert.True(OnlyTheVictim(), string.Join("\n", failures.DefaultIfEmpty("ninguém reprovou")));

        IReadOnlyList<string> Failures() => SystemCostRatchet.TimeFailures(SystemCostRatchet.Summarize(slowed).Systems, SystemCostRatchet.Summarize(before).Systems);
        bool OnlyTheVictim() => failures.Count > 0 && failures.All(f => f.StartsWith(victim + ":"));
    }

    private sealed class Waiting(ISimulationSystem inner) : ISimulationSystem
    {
        public string Name => inner.Name;
        public TickFrequency Frequency => inner.Frequency;

        public void Tick(WorldState world, TickContext ctx)
        {
            for (long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 15 / 100_000; Stopwatch.GetTimestamp() < until;) { }
            inner.Tick(world, ctx);
        }

        public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt) => inner.HandleEvent(world, ctx, evt);
    }
}

/// <summary>#158: grava o teto. <c>LW_RECORD_SYSTEM_COSTS=1 bash scripts/test.sh --project longrunning --filter Record_system_costs</c>, com a
/// máquina parada: 9 rodadas a 1.000 e 5 a 5.000. <c>=bytes</c> (com <c>DOTNET_TieredCompilation=0</c>) grava só a alocação, sem máquina parada.</summary>
[Trait("Category", "Measure")]
public class SystemCostRecorder(ITestOutputHelper output)
{
    [Fact]
    public void Record_system_costs_when_explicitly_requested()
    {
        string? mode = Environment.GetEnvironmentVariable(SystemCostRatchet.RecordVariable);
        if (mode is not ("1" or "bytes")) return;
        Assert.True(SystemCostRatchet.OptimizedFromTheStart == (mode == "bytes"),
            $"bytes gravam com {SystemCostRatchet.TieredCompilationVariable}=0 e o tempo sem ela: é o modo em que cada teto é conferido");
        foreach (var (population, rounds) in mode == "1" ? new[] { (ScaleScenarioFixture.PopulationSmall, 9), (ScaleScenarioFixture.PopulationLarge, 5) } : [(ScaleScenarioFixture.PopulationSmall, 1)])
        {
            var sample = SystemCostRatchet.Measure(population, rounds);
            SystemCostRatchet.Record(population, sample, bytesOnly: mode == "bytes");
            output.WriteLine($"{population}: {sample.MicrosPerNpcTick:F3} µs por NPC-tick, referência {sample.ReferenceMilliseconds:F0} ms, coleta {sample.Collection:F3} × a referência, JIT: {SystemCostRatchet.JitMode}");
        }
    }
}
