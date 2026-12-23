using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cosmos;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: o lugar da vila que o mapa do cenário precisa antes de o mundo existir (<c>Planet.Atmosphere.Settlement</c>): o mesmo planeta, com a
/// mesma luz, que a cidade vai usar. O último planeta desenhado fica guardado até o mundo ser criado: a prévia do Novo mundo paga por
/// semente, não por pedido, e a criação aproveita o dela.</summary>
internal static class ScenarioPlanet
{
    private static volatile PlanetState? _drawn;

    public static Result<WorldPlace> Settle(JsonObject root, WeatherRules weather, ulong seed)
    {
        var cosmos = CosmosScenarioBlock.Load(root[CosmosScenarioBlock.Key]);
        if (!cosmos.IsSuccess) return Result<WorldPlace>.Fail(cosmos.Error!);
        var lit = CosmosClimate.Apply(ClimateRules.Default with { Weather = weather }, cosmos.Value, seed, PlanetAstronomy.Calendar(weather.Planet!),
            root["Climate"]?["Weather"]?["Planet"]?["Atmosphere"] as JsonObject);
        if (!lit.IsSuccess) return Result<WorldPlace>.Fail(lit.Error!);
        _drawn = PlanetClimates.Of(lit.Value!.Weather!.Planet, seed)!;
        return WorldPlace.In(_drawn, weather) is { } place ? Result<WorldPlace>.Ok(place)
            : Result<WorldPlace>.Fail("Climate.Weather.Planet.Tectonics: o planeta não tem terra");
    }

    /// <summary>O mundo criado já segura o planeta dele.</summary>
    public static void Release() => _drawn = null;
}
