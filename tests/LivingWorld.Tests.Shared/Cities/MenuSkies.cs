using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;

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
}
