using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: o bloco Cosmos dentro do mundo: opcional, no snapshot e sem efeito enquanto nada acontece no céu.</summary>
public sealed class CosmosWorldStateTests
{
    private static (WorldState World, WorldClock Clock) Village(CosmosRules? cosmos)
    {
        var made = ScenarioRunner.Create(seed: 7, initialPopulation: 20, historyRules: HistoryRules.Default);
        made.World.UseCosmos(cosmos);
        return made;
    }

    [Fact]
    public void Without_the_block_the_snapshot_does_not_mention_the_cosmos()
    {
        var (world, _) = Village(null);
        Assert.Null(world.Cosmos);
        Assert.DoesNotContain("Cosmos", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        Assert.Null(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).Cosmos); // o mundo salvo antes do cosmos volta sem ele

        var (off, _) = Village(new CosmosRules { Enabled = false });
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(off));
    }

    /// <summary>O bloco como o motor o gravava no dia em que o cosmos entrou (#713): campo novo de regra tem de ficar fora do JSON enquanto for o
    /// padrão, senão o hash do mundo salvo muda e ele não abre mais.</summary>
    [Fact]
    public void A_world_saved_when_the_cosmos_came_in_reopens_with_the_same_hash()
    {
        string path = Path.Combine(Cities.SandboxFixtures.RepoRoot(), "tests", "fixtures", "cosmos", "saved-rules-713.json");
        var rules = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(Village(new CosmosRules()).World))!;
        saved["CosmosRules"] = rules.DeepClone();

        var world = WorldSnapshot.Deserialize(saved.ToJsonString());
        var written = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(rules, written["CosmosRules"]), written["CosmosRules"]!.ToJsonString());
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(saved, written));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _))));
    }

    [Fact]
    public void The_universe_survives_the_snapshot_and_is_the_same_on_both_sides()
    {
        var (world, _) = Village(SolarRules());
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash( // o formato binário dos saves
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _))));
        Assert.Equal(world.Cosmos!.UniverseId, back.Cosmos!.UniverseId);
        Assert.Equal(world.Cosmos.Home.Bodies.Select(b => b.Orbit), back.Cosmos.Home.Bodies.Select(b => b.Orbit));
        var sector = world.Cosmos.Home.Star.Address.Sector;
        Assert.Equal(world.Cosmos.StarsIn(sector).ToList(), back.Cosmos.StarsIn(sector).ToList());
    }

    [Theory]
    [InlineData("""{ "Cosmos": { "Galaxia": {} } }""", "Cosmos.Galaxia")]
    [InlineData("""{ "Cosmos": { "Galaxy": { "RadiusLy": "x" } } }""", "Cosmos.Galaxy.RadiusLy")]
    [InlineData("""{ "Cosmos": { "Galaxy": { "RadiusLy": -1 } } }""", "Cosmos.Galaxy.RadiusLy")]
    [InlineData("""{ "Cosmos": { "Stars": null } }""", "Cosmos.Stars")]
    public void A_bad_field_is_refused_with_its_path(string json, string path)
    {
        var loaded = CosmosScenarioBlock.Load(json);
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(path, loaded.Error, StringComparison.Ordinal);
    }
}
