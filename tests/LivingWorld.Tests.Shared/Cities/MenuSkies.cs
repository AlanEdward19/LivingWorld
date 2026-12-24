using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#1179: acha a semente em que o céu do menu tem o que o teste precisa. Quem chega é função pura da semente e do dado: procurar custa
/// milissegundos por semente, e nenhum número fica escolhido a dedo.</summary>
public static class MenuSkies
{
    public const long Day = 86_400_000;

    /// <summary>A primeira semente em que o universo do período do menu serve.</summary>
    public static ulong FirstSeed(string period, Func<CosmosWorld, bool> fits)
    {
        var (world, _) = MenuWorlds.Load(period, 1);
        var planet = (world.ClimateRules.Weather ?? WeatherRules.Default).PlanetOrDefault();
        return Enumerable.Range(1, 5000).AsParallel().AsOrdered().WithMergeOptions(ParallelMergeOptions.NotBuffered).Select(s => (ulong)s)
            .First(s => fits(new CosmosWorld(world.CosmosRules!, s, planet, world.Calendar)));
    }

    /// <summary>A primeira semente em que uma criança chega sozinha no primeiro ano, e o dia em que chega.</summary>
    public static (ulong Seed, Castaway Child) FirstChild(string period)
    {
        IReadOnlyList<Castaway> Coming(CosmosWorld sky) => sky.Events.Castaways(0, 360 * Day);
        ulong seed = FirstSeed(period, sky => Coming(sky) is [{ ArriveAgeYears: < 10 }]);
        return (seed, Coming(MenuWorlds.Load(period, seed).World.Cosmos!)[0]);
    }
}
