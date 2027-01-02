using System.Diagnostics;
using System.Text.Json;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Performance;

public class TransportModelReport
{
    [Fact]
    [Trait("Category", "Report")]
    public void Observe()
    {
        if (Environment.GetEnvironmentVariable("LW_MODELS_OUT") is not { Length: > 0 } output) return;
        int years = int.Parse(Environment.GetEnvironmentVariable("LW_MODELS_YEARS")!);
        int seeds = int.Parse(Environment.GetEnvironmentVariable("LW_MODELS_SEEDS")!);
        ulong first = ulong.Parse(Environment.GetEnvironmentVariable("LW_MODELS_FIRST") ?? "1");
        var runs = ParallelSeeds.Map(first, first + (ulong)seeds - 1, seed =>
            seed % 2 == 0 ? new[] { Run(seed, years, false), Run(seed, years, true) } : new[] { Run(seed, years, true), Run(seed, years, false) });
        File.WriteAllText(output, JsonSerializer.Serialize(runs.SelectMany(pair => pair), new JsonSerializerOptions { WriteIndented = true }));
    }

    private static object Run(ulong seed, int years, bool models)
    {
        var rules = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules) with { TransportModels = models };
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: ScenarioRunner.RegionalCostWeights);
        Assert.Empty(world.Invention!.Designs);
        Assert.Null(world.Invention.TransportModels);
        int hours = world.Calendar.HoursPerDay;
        long days = years * world.Calendar.HoursPerYear / hours;
        long npcTicks = 0, before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (long day = 0; day < days; day++)
        {
            npcTicks += (long)world.AliveNpcIndex.Alive.Count * hours;
            clock.Run(world, hours);
        }
        double microsPerNpcTick = Stopwatch.GetElapsedTime(start).TotalMicroseconds / Math.Max(1, npcTicks);
        double bytesPerNpcTick = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)Math.Max(1, npcTicks);
        var tally = world.InventionTally;
        return new
        {
            seed,
            years,
            models,
            tally.ModelsStarted,
            tally.ModelsBuilt,
            tally.ModelsChangedChoice,
            tally.ModelsKeptWalking,
            tally.HaulInventions,
            tally.HaulTrips,
            survivors = world.AliveNpcIndex.Alive.Count,
            npcTicks,
            microsPerNpcTick,
            bytesPerNpcTick,
            hash = WorldSnapshot.CanonicalHash(world),
        };
    }
}
