using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Simulation.Packs.Cosmos;

/// <summary>#106: <c>Cosmos</c> num pacote: estrelas, corpos, cinturões e eventos do céu somam por <c>Id</c>. O validador é o do próprio cenário (#688), que já recusa campo
/// desconhecido, mais a conferência que só dá para fazer com o universo montado (o alvo de um fim de mundo, o porto de uma viagem).</summary>
public sealed class CosmosPackBlock : IPackBlock
{
    public string Id => CosmosScenarioBlock.Key;

    public PackShape Shape { get; } = new(AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var loaded = CosmosScenarioBlock.Load(scenario[Id]);
        if (!loaded.IsSuccess) return Result<Unit>.Fail(loaded.Error!);
        if (loaded.Value is not { } rules) return Result<Unit>.Ok(Unit.Value);
        var climate = WorldRulesScenarioLoader.LoadClimate(scenario.ToJsonString());
        if (!climate.IsSuccess) return Result<Unit>.Fail(climate.Error!);
        var planet = (climate.Value?.Weather ?? LivingWorld.Domain.Climate.WeatherRules.Default).PlanetOrDefault();
        ulong seed = scenario["Seed"] is JsonValue value && value.TryGetValue(out ulong declared) ? declared : 0;
        return WorldEnds.Error(new CosmosWorld(rules, seed, planet, PlanetAstronomy.Calendar(planet))) is { } error
            ? Result<Unit>.Fail($"{Id}.{error}")
            : Result<Unit>.Ok(Unit.Value);
    }
}
