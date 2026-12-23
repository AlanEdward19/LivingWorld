using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#311: com o bloco <c>Cosmos</c>, a luz que chega ao planeta, a gravidade e a pressão do ar são as da estrela e do corpo dele: o clima
/// sai do mesmo sol que o céu mostra. Só com <c>Planet.Atmosphere</c>; sem os dois blocos, nada muda.</summary>
public static class CosmosClimate
{
    /// <param name="authored">O bloco <c>Planet.Atmosphere</c> do cenário: escrever ali o que o universo já diz seria uma segunda fonte.</param>
    public static Result<ClimateRules?> Apply(
        ClimateRules? climate, CosmosRules? rules, ulong seed, WorldCalendar calendar, System.Text.Json.Nodes.JsonObject? authored)
    {
        if (rules is null || climate?.Weather is not { Planet: { Atmosphere: { } air } planet } weather) return Result<ClimateRules?>.Ok(climate);
        foreach (string field in new[] { nameof(air.SolarConstantWm2), nameof(air.SurfacePressureHPa), nameof(air.GravityMs2) })
            if (authored?.Any(p => string.Equals(p.Key, field, StringComparison.OrdinalIgnoreCase)) == true)
                return Result<ClimateRules?>.Fail($"Climate.Weather.Planet.Atmosphere.{field}: com o bloco Cosmos, vem da estrela e do planeta dele");
        var cosmos = new CosmosWorld(rules, seed, planet, calendar);
        var lit = air with
        {
            SolarConstantWm2 = EarthSolarConstantWm2 * cosmos.Home.Insolation(cosmos.World),
            SurfacePressureHPa = (cosmos.World.Atmosphere?.PressureKPa ?? 0) * 10,
            GravityMs2 = cosmos.World.GravityMs2,
        };
        if (AtmosphereRules.Validate(lit) is { } error)
            return Result<ClimateRules?>.Fail($"Cosmos.Home: não dá para tirar o clima deste planeta (Climate.Weather.Planet.Atmosphere.{error})");
        return Result<ClimateRules?>.Ok(climate with { Weather = weather with { Planet = planet with { Atmosphere = lit } } });
    }

    /// <summary>Luz que chega à Terra (W/m²; Kopp e Lean 2011): a unidade de <see cref="PlanetarySystem.Insolation"/>.</summary>
    private const double EarthSolarConstantWm2 = 1361;
}
