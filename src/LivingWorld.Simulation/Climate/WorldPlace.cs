using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: onde o mapa do mundo está no planeta (graus): a latitude pedida pelo tempo e a longitude da terra que o
/// planeta tem ali, ou a terra que a gente escolheu. Fonte
/// única do clima, das tempestades, do sol, dos eventos do céu e do mapa do cliente.</summary>
public sealed record WorldPlace(double LatitudeDeg, double LongitudeDeg)
{
    public static WorldPlace Of(ClimateRules climate, ulong seed)
    {
        var weather = climate.Weather ?? WeatherRules.Default;
        if (weather.Site is { } site) return new WorldPlace(site.LatitudeDeg, site.LongitudeDeg);
        if (weather.Planet is not { Tectonics: { } rules } planet) return new WorldPlace(weather.LatitudeDeg, 0);
        return On(PlanetTectonics.Generate(rules, planet.RadiusKm, seed).WithSeaLevel(planet.Ocean?.SeaLevelM ?? 0), rules, weather.LatitudeDeg)
            ?? new WorldPlace(weather.LatitudeDeg, rules.SiteLongitudeDeg);
    }

    /// <summary>O lugar num planeta com clima: onde gente fundaria a vila, se o cenário declara <c>Settlement</c>; senão, o pedido.</summary>
    internal static WorldPlace? In(PlanetState state, WeatherRules weather)
    {
        var (map, tectonics) = (state.Map, weather.Planet!.Tectonics!);
        if (weather.Planet.Atmosphere?.Settlement is not { } settlement) return On(map, tectonics, weather.LatitudeDeg);
        int cell = settlement.Choose(map, state.Climate, weather.LatitudeDeg, tectonics.SiteLongitudeDeg);
        return cell < 0 ? null : new WorldPlace(map.LatitudeOf(cell / map.Width), map.LongitudeOf(cell % map.Width));
    }

    /// <summary>A longitude pedida se ali é terra; se é mar, a da terra escolhida. Nulo se a latitude inteira é mar.</summary>
    internal static WorldPlace? On(TectonicMap map, TectonicsRules rules, double latitudeDeg)
    {
        if (PlanetTectonics.Site(map, rules, latitudeDeg, rules.SiteLongitudeDeg) is not { IsSuccess: true, Value: { } land }) return null;
        bool asked = map.ColumnOf(rules.SiteLongitudeDeg) == map.ColumnOf(land.LongitudeDeg);
        return new WorldPlace(latitudeDeg, asked ? rules.SiteLongitudeDeg : land.LongitudeDeg);
    }
}
