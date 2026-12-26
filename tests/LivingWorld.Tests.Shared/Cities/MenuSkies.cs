using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#1179: acha a semente em que o céu do menu tem o que o teste precisa. Quem chega é função pura da semente e do dado: procurar custa
/// milissegundos por semente, e nenhum número fica escolhido a dedo.</summary>
public static class MenuSkies
{
    public const long Day = 86_400_000;

    private const int Seeds = 5000;

    /// <summary>A primeira semente em que o universo do período do menu serve; <paramref name="wanted"/> diz, no erro, o que se procurava.</summary>
    public static ulong FirstSeed(string period, string wanted, Func<CosmosWorld, bool> fits)
    {
        var (world, _) = MenuWorlds.Load(period, 1);
        var planet = (world.ClimateRules.Weather ?? WeatherRules.Default).PlanetOrDefault();
        ulong seed = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().WithMergeOptions(ParallelMergeOptions.NotBuffered).Select(s => (ulong)s)
            .FirstOrDefault(s => fits(new CosmosWorld(world.CosmosRules!, s, planet, world.Calendar)));
        return seed != 0 ? seed : throw new InvalidOperationException($"Nenhuma das sementes 1 a {Seeds} de '{period}' tem: {wanted}. O dado do céu do menu mudou?");
    }

    /// <summary>A primeira semente em que uma criança chega sozinha no primeiro ano, e o dia em que chega.</summary>
    public static (ulong Seed, Castaway Child) FirstChild(string period)
    {
        IReadOnlyList<Castaway> Coming(CosmosWorld sky) => sky.Events.Castaways(0, 360 * Day);
        ulong seed = FirstSeed(period, "uma criança, sozinha, que chega no primeiro ano", sky => Coming(sky) is [{ ArriveAgeYears: < 10 }]);
        return (seed, Coming(MenuWorlds.Load(period, seed).World.Cosmos!)[0]);
    }

    /// <summary>As primeiras sementes em que <paramref name="artifact"/> cai do céu no primeiro ano, e o tick em que isso é sorteado (a queda é de um a dois dias
    /// depois). O sorteio é o do motor, e só depende da semente: nenhum mundo roda para procurar.</summary>
    public static IReadOnlyList<(ulong Seed, long Tick)> FirstFalls(string period, string artifact, int count)
    {
        var (world, _) = MenuWorlds.Load(period, 1);
        long day = world.Calendar.HoursPerDay, year = world.Calendar.HoursPerYear;
        double perDay = PowerArrivals.FallsPerDay(world, world.CosmosRules!, world.Extraordinary.Origins!.Artifacts.Single(a => a.Id == artifact).Arrival!);
        var found = Enumerable.Range(1, 60 * Seeds).AsParallel().AsOrdered().WithMergeOptions(ParallelMergeOptions.NotBuffered).Select(s =>
        {
            var rng = new WorldRngRegistry((ulong)s);
            for (long tick = day; tick < year; tick += day)
                if (rng.OneShot(PowerArrivals.FallKey(artifact, tick)).NextDouble() < perDay) return ((ulong)s, tick);
            return (0UL, 0L);
        }).Where(x => x.Item2 > 0).Take(count).ToList();
        return found.Count == count ? found : throw new InvalidOperationException($"Só {found.Count} sementes de '{period}' têm '{artifact}' no primeiro ano. A taxa do dado mudou?");
    }
}
