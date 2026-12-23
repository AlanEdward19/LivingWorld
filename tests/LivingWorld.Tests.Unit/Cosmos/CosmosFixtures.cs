using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Cosmos;

namespace LivingWorld.Tests.Unit.Cosmos;

internal static class CosmosFixtures
{
    public const long Day = 86_400_000;

    /// <summary>O instante 0 de <c>scenarios/cosmos/solar.json</c>.</summary>
    public static readonly DateTime Epoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly Lazy<string> SolarJson = new(() =>
        File.ReadAllText(Path.Combine(Cities.SandboxFixtures.RepoRoot(), "scenarios", "cosmos", "solar.json")));

    public static JsonObject Solar() => JsonNode.Parse(SolarJson.Value)!.AsObject();

    public static CosmosRules SolarRules() => CosmosScenarioBlock.Load(SolarJson.Value) is { IsSuccess: true } ok
        ? ok.Value! : throw new InvalidOperationException(CosmosScenarioBlock.Load(SolarJson.Value).Error);

    public static PlanetRules SolarPlanet() => Solar()["Climate"]!["Weather"]!["Planet"].Deserialize<PlanetRules>()!;

    public static CosmosWorld SolarWorld(ulong seed = 1) => Of(SolarRules(), seed, SolarPlanet());

    public static CosmosWorld Of(CosmosRules rules, ulong seed = 1, PlanetRules? planet = null) =>
        new(rules, seed, planet ?? PlanetRules.Earth, PlanetAstronomy.Calendar(planet ?? PlanetRules.Earth));
}
