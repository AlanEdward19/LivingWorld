using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#910: as mudanças que o período declara valem também depois de salvar e carregar o mundo.</summary>
public class PeriodRulesSaveTests
{
    private const int LastTick = 60;

    /// <summary>Some um ofício e surge outro mais tarde: salvar entre as duas regras prova também a ordem do catálogo.</summary>
    private const string VanishThenEmerge = """
        [{ "Kind": "Disappear", "SourceProfessionIds": [2], "TriggerTick": 20 }, { "Kind": "Emerge", "TargetProfessionIds": [9], "TriggerTick": 40 }]
        """;

    [Theory]
    [InlineData("""[{ "Kind": "Disappear", "SourceProfessionIds": [4], "TriggerTick": 40 }]""", 10)]
    [InlineData("""[{ "Kind": "Emerge", "TargetProfessionIds": [9], "TriggerTick": 40 }]""", 10)]
    [InlineData("""[{ "Kind": "Merge", "SourceProfessionIds": [1, 2], "TargetProfessionIds": [9], "TriggerTick": 40 }]""", 10)]
    [InlineData("""[{ "Kind": "Split", "SourceProfessionIds": [4], "TargetProfessionIds": [8, 9], "TriggerTick": 40 }]""", 10)]
    [InlineData(VanishThenEmerge, 10)]
    [InlineData(VanishThenEmerge, 30)]
    [InlineData(VanishThenEmerge, 50)]
    public void Running_straight_and_running_with_a_save_in_the_middle_give_the_same_world(string rules, int saveAt)
    {
        var (straight, clock) = Load(rules);
        int[] before = [.. straight.PopulationCatalog.ProfessionIds];
        clock.Run(straight, saveAt);
        _ = WorldSnapshot.CanonicalHash(straight); // o hash de antes da regra não pode ficar guardado para depois dela
        WorldState[] reopened = [WorldSnapshot.Deserialize(WorldSnapshot.Serialize(straight)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(straight, out _))];
        clock.Run(straight, LastTick - saveAt);

        Assert.NotEqual(before.Order(), straight.PopulationCatalog.ProfessionIds.Order());
        Assert.True(IncrementalHasher.MatchesCanonical(straight));
        foreach (var copy in reopened)
        {
            new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: copy.Extraordinary)).Run(copy, LastTick - saveAt);
            Assert.Equal(straight.PopulationCatalog.ProfessionIds, copy.PopulationCatalog.ProfessionIds);
            Assert.Equal(WorldSnapshot.CanonicalHash(straight), WorldSnapshot.CanonicalHash(copy));
        }
    }

    [Fact]
    public void A_world_without_rules_does_not_write_the_field()
    {
        var (world, _) = Load("[]");

        Assert.False(Saved(world).ContainsKey(nameof(WorldState.PeriodRules)));
    }

    [Fact]
    public void A_world_saved_before_the_field_still_opens_with_the_hash_it_had()
    {
        var (world, _) = Load(VanishThenEmerge);
        var old = Saved(world);
        Assert.True(old.Remove(nameof(WorldState.PeriodRules)));

        var reopened = WorldSnapshot.Deserialize(old.ToJsonString());

        world.UsePeriodRules(null); // o mesmo mundo como a versão anterior o gravava
        Assert.Null(reopened.PeriodRules);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 24);
    }

    private static JsonObject Saved(WorldState world) => JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();

    private static (WorldState World, WorldClock Clock) Load(string rules)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepoRoot(), "scenarios", "default.json")))!.AsObject();
        root["Dynamics"] = new JsonObject { ["TransformationRules"] = JsonNode.Parse(rules) };
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado a partir de " + AppContext.BaseDirectory);
    }
}
