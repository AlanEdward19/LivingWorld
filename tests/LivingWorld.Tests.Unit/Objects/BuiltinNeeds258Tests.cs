using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#258: fome, sede, sono e social no mesmo bloco <c>Needs</c> das outras necessidades, sem mudar o mundo de quem não o usa: as duas formas de escrever o cenário dão o mesmo hash.</summary>
public class BuiltinNeeds258Tests
{
    private static readonly (string Need, string Field, string Root)[] Moved =
    [
        ("hunger", "decayPerHour", "HungerDecayPerHour"), ("hunger", "mealDeficit", "MealTimeDeficit"), ("hunger", "sleepFactor", "SleepHungerFactor"),
        ("hunger", "survivalHours", "StarvationSurvivalHours"), ("thirst", "decayPerHour", "ThirstDecayPerHour"), ("thirst", "sleepFactor", "SleepThirstFactor"),
        ("sleep", "decayPerHour", "SleepDecayPerHour"), ("sleep", "recoverPerHour", "SleepRecoverPerHour"), ("sleep", "nightHours", "SleepNightHours"), ("social", "decayPerHour", "SocialDecayPerHour"),
    ];

    private static JsonObject BigWorld() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "default.json")))!.AsObject();

    private static JsonObject ToBlock(JsonObject root)
    {
        var needs = new JsonArray();
        foreach (var group in Moved.GroupBy(m => m.Need))
        {
            var entry = new JsonObject { ["id"] = group.Key };
            foreach (var (_, field, name) in group)
                if (root[name] is { } value) { entry[field] = value.DeepClone(); root.Remove(name); }
            needs.Add(entry);
        }

        root["Needs"] = needs;
        return root;
    }

    private static JsonObject ToRootFields(JsonObject root)
    {
        foreach (var (need, field, name) in Moved)
            if (SandboxFixtures.Need(root, need)[field] is { } value) root[name] = value.DeepClone();
        root.Remove("Needs"); // a variação de partida volta a ser a do catálogo (NeedStartJitter, os mesmos pontos)
        return root;
    }

    private static string HashAfter(JsonObject root, int ticks)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        loaded.Value.Clock.Run(loaded.Value.World, ticks);
        return WorldSnapshot.CanonicalHash(loaded.Value.World);
    }

    private static string ErrorOf(Action<JsonObject> edit)
    {
        var root = SandboxFixtures.Parse();
        edit(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        return loaded.Error!;
    }

    [Fact]
    public void The_big_world_with_the_four_needs_in_the_block_has_the_same_hash()
    {
        Assert.NotNull(BigWorld()["HungerDecayPerHour"]);
        Assert.Equal(HashAfter(BigWorld(), 72), HashAfter(ToBlock(BigWorld()), 72));
    }

    [Fact]
    public void The_sandbox_declares_the_four_needs_in_the_block_and_lives_the_same_as_with_the_root_fields()
    {
        var period = SandboxFixtures.Parse();
        Assert.Equal(["hunger", "thirst", "sleep", "social"], period["Needs"]!.AsArray().Select(n => n!["id"]!.ToString()));
        Assert.All(Moved, m => Assert.False(period.ContainsKey(m.Root)));

        Assert.Equal(HashAfter(ToRootFields(SandboxFixtures.Parse()), 24), HashAfter(period, 24));
    }

    [Fact]
    public void The_block_drives_the_body_of_everyone()
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Need(root, "social")["decayPerHour"] = 2.5;
        SandboxFixtures.Need(root, "hunger")["mealDeficit"] = 20;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;

        Assert.Equal(20, world.NeedsRules.MealTimeDeficit);
        Assert.All(world.Npcs, n => Assert.Equal(2.5, n.SocialNeed.DecayRatePerHour));
    }

    [Fact]
    public void The_start_level_of_one_need_wins_over_the_catalog_and_the_others_stay()
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Need(root, "hunger")["variation"] = new JsonObject { ["jitter"] = 3 };
        SandboxFixtures.Need(root, "sleep").Remove("variation");
        SandboxFixtures.Need(root, "social")["startCurve"] = new JsonArray(new JsonArray(0, 40));
        var needs = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World.ObjectCatalog!.Needs!;

        Assert.Equal(3, needs.StartJitter!["hunger"]);
        Assert.Equal(10, needs.StartJitter["sleep"]); // o do catálogo
        Assert.Equal(40, needs.StartCurve!["social"].Single().Level);
        Assert.True(needs.StartCurve["hunger"].Count > 1); // a do catálogo
    }

    [Fact]
    public void Each_mistake_is_refused_with_the_path_the_scenario_wrote()
    {
        Assert.Contains("Needs[0].decayPerHour", ErrorOf(r => SandboxFixtures.Need(r, "hunger")["decayPerHour"] = -1));
        Assert.Contains("Needs[0].decayPerHour", ErrorOf(r => SandboxFixtures.Need(r, "hunger").Remove("decayPerHour")));
        Assert.Contains("Needs[0].mealDeficit", ErrorOf(r => SandboxFixtures.Need(r, "hunger")["mealDeficit"] = 900));
        Assert.Contains("Needs[1].decayPerHour", ErrorOf(r => r["ThirstDecayPerHour"] = 3)); // o mesmo valor em dois lugares
        Assert.Contains("Needs[1].recoverPerHour", ErrorOf(r => SandboxFixtures.Need(r, "thirst")["recoverPerHour"] = 3));
        Assert.Contains("Needs[3].urgentBelow", ErrorOf(r => SandboxFixtures.Need(r, "social")["urgentBelow"] = 30));
        Assert.Contains("Needs[3].variation", ErrorOf(r => SandboxFixtures.Need(r, "social")["variation"] = new JsonObject { ["traits"] = new JsonObject() }));
        Assert.Contains("Needs[3].variation.jitter", ErrorOf(r => SandboxFixtures.Need(r, "social")["variation"] = new JsonObject { ["jitter"] = 80 }));
        Assert.Contains("Needs[3].variation.jitter", ErrorOf(r => r["NeedStartJitter"] = new JsonObject { ["social"] = 5 }));
        Assert.Contains("Needs[4].id", ErrorOf(r => r["Needs"]!.AsArray().Add(new JsonObject { ["id"] = "sleep", ["decayPerHour"] = 4 })));
    }

    [Fact]
    public void A_start_level_without_a_need_catalog_is_refused_instead_of_ignored()
    {
        var root = ToBlock(BigWorld());
        SandboxFixtures.Need(root, "hunger")["variation"] = new JsonObject { ["jitter"] = 3 };

        Assert.Contains("Needs[0].variation.jitter", ObjectCatalogScenarioLoader.Load(root).Error);
    }

    [Fact]
    public void The_scenario_already_joined_with_its_catalogs_loads_again_into_the_same_world()
    {
        var joined = SandboxFixtures.Parse();
        Assert.True(HomeLifeLoader.Extend(joined).IsSuccess);

        Assert.Equal(HashAfter(SandboxFixtures.Parse(), 6), HashAfter(joined, 6));
    }
}
