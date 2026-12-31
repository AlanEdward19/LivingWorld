using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: onde o mapa do mundo está no planeta (graus): a latitude pedida pelo tempo e a longitude da terra que o
/// planeta tem ali, ou a terra que a gente escolheu. Fonte
/// única do clima, das tempestades, do sol, dos eventos do céu e do mapa do cliente.</summary>
public sealed record WorldPlace(double LatitudeDeg, double LongitudeDeg)
{
    /// <summary>O lugar gravado: o que o clima achou ou, sem ele, a longitude da tectônica como o mundo a guarda. Não se refaz ao abrir (#876): o
    /// mundo de antes do #751 vivia na longitude pedida, mesmo no mar, e o céu dele é o de lá.</summary>
    public static WorldPlace Of(ClimateRules climate)
    {
        var weather = climate.Weather ?? WeatherRules.Default;
        return weather.Site is { } site ? new WorldPlace(site.LatitudeDeg, site.LongitudeDeg)
            : new WorldPlace(weather.LatitudeDeg, weather.Planet?.Tectonics?.SiteLongitudeDeg ?? 0);
    }

    /// <summary>Ao criar o mundo com cosmos e placas mas sem clima do planeta: grava a longitude da terra em que ele nasce no lugar da pedida, se ela
    /// cai no mar. Sem cosmos ninguém lê a longitude, e as regras ficam como o cenário as escreveu.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(climate))]
    public static ClimateRules? Settled(ClimateRules? climate, bool cosmos, ulong seed)
    {
        if (!cosmos || climate?.Weather is not { Site: null, Planet: { Tectonics: { } rules } planet } weather) return climate;
        var map = PlanetTectonics.Generate(rules, planet.RadiusKm, seed).WithSeaLevel(planet.Ocean?.SeaLevelM ?? 0);
        if (On(map, rules, weather.LatitudeDeg) is not { } land || land.LongitudeDeg == rules.SiteLongitudeDeg) return climate;
        return climate with { Weather = weather with { Planet = planet with { Tectonics = rules with { SiteLongitudeDeg = land.LongitudeDeg } } } };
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
