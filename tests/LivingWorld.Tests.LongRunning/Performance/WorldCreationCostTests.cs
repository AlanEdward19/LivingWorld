using System.Diagnostics;
using System.Globalization;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Timing")] // mede tempo de relógio: fase quieta do verify.sh
public class WorldCreationCostTests
{
    [Fact]
    public void Creating_six_thousand_npcs_records_the_median_of_three_runs()
    {
        ScenarioRunner.Create(42, initialPopulation: 6000); // mesmo caminho aquecido fora da medição
        var samples = new List<double>();
        var allocated = new List<long>();
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("LW_CREATION_COST_SAMPLES"), out int asked) ? asked : 3;
        for (int i = 0; i < rounds; i++)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long before = GC.GetTotalAllocatedBytes(precise: true); // o processo inteiro: a criação usa mais de uma thread
            var watch = Stopwatch.StartNew();
            var (world, _) = ScenarioRunner.Create(42, initialPopulation: 6000);
            watch.Stop();
            allocated.Add(GC.GetTotalAllocatedBytes(precise: true) - before);
            Assert.Equal(6000, world.Npcs.Count);
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }
        if (Environment.GetEnvironmentVariable("LW_CREATION_COST_OUT") is { } path)
            File.WriteAllText(path, string.Join(",", samples.Select(s => s.ToString("F3", CultureInfo.InvariantCulture))) + "\n"
                + string.Join(",", allocated.Select(a => a.ToString(CultureInfo.InvariantCulture)))); // 1ª linha: ms; 2ª: bytes
    }
}
