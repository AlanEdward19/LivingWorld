using System.Diagnostics;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Cosmos;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#688: o setor mais denso da galáxia sai em menos de 5 ms (aceite).</summary>
[Trait("Category", "Timing")]
public sealed class CosmosSectorTimingTests
{
    [Fact]
    public void Densest_sector_is_generated_in_less_than_5_ms()
    {
        var world = new CosmosWorld(new CosmosRules(), 42, PlanetRules.Earth, PlanetAstronomy.Calendar(PlanetRules.Earth));
        // onde a galáxia é mais densa: o bojo setor a setor e o resto do disco por amostra
        var near = from x in Enumerable.Range(-12, 25) from y in Enumerable.Range(-12, 25) from z in Enumerable.Range(-6, 13) select new SectorCoord(x, y, z);
        var disk = from x in Enumerable.Range(-60, 121) from y in Enumerable.Range(-60, 121) select new SectorCoord(x * 43, y * 43, 0);
        var densest = near.Concat(disk).MaxBy(s => Galaxy.Count(world.Rules.Galaxy, world.Seed, s));
        int count = 0;
        double best = double.MaxValue;
        // Meio segundo de aquecimento: antes disso a conta ainda roda no código não otimizado do JIT.
        long begin = Stopwatch.GetTimestamp();
        for (int i = 0; i < 60 || Stopwatch.GetElapsedTime(begin).TotalSeconds < 1; i++)
        {
            long start = Stopwatch.GetTimestamp();
            count = world.StarsIn(densest).Count();
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        Console.WriteLine($"setor {densest}: {count} estrelas em {best:F2} ms");
        Assert.True(count >= 2000, $"setor de teste com só {count} estrelas");
        Assert.True(best < 5, $"{count} estrelas em {best:F2} ms");
    }
}
