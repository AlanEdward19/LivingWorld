using System.Diagnostics;
using System.Globalization;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#310: custo de gerar a tectônica da Terra (grade 180 × 90, 12 placas, 10 pontos quentes). Roda uma vez por mundo
/// carregado com <c>Planet.Tectonics</c>, nunca no tick. Mediana de 3; teto folgado só para pegar regressão de ordem de grandeza.
/// <c>LW_TECTONICS_COST_OUT</c> grava as amostras (ms).</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Measure")]
[Trait("Category", "Timing")] // mede tempo de relógio: fase quieta do verify.sh
public class PlanetTectonicsCostTests
{
    [Fact]
    public void Generating_the_earth_tectonics_records_the_median_of_three_runs()
    {
        PlanetTectonics.Generate(TectonicsRules.Earth, 6371, 1); // aquece o JIT fora da medição
        var samples = new List<double>();
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            var map = PlanetTectonics.Generate(TectonicsRules.Earth, 6371, 42);
            watch.Stop();
            Assert.Equal(180 * 90, map.CellCount);
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        Assert.True(samples[1] < 2000, $"tectônica da Terra levou {samples[1]:F0} ms (mediana)");
        if (Environment.GetEnvironmentVariable("LW_TECTONICS_COST_OUT") is { } path)
            File.WriteAllText(path, string.Join(",", samples.Select(s => s.ToString("F3", CultureInfo.InvariantCulture))));
    }
}
