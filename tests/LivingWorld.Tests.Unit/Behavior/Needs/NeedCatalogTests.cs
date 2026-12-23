using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior.Needs;

/// <summary>#147: o catálogo de necessidades como dado do cenário: o formato antigo continua, as quatro de sempre no catálogo dão o mundo de sempre, e
/// o erro nomeia o campo.</summary>
public class NeedCatalogTests
{
    private const string Village = "vila-pequena";

    /// <summary>As quatro do corpo nos campos soltos, sem o bloco (o formato antigo).</summary>
    private static void OldFormat(JsonObject root)
    {
        root.Remove(DefaultNeeds.Block);
        (root["HungerDecayPerHour"], root["ThirstDecayPerHour"], root["SleepDecayPerHour"], root["SocialDecayPerHour"]) = (2.0, 3.0, 1.5, 1.0);
    }

    private static string HashAfter(int days, Action<JsonObject>? edit)
    {
        var (world, clock) = MenuWorlds.Load(Village, 3, edit);
        clock.Run(world, days * world.Calendar.HoursPerDay);
        return WorldSnapshot.CanonicalHash(world);
    }

    [Fact]
    public void The_four_body_needs_in_the_catalog_give_the_same_world_as_the_old_fields()
    {
        string old = HashAfter(10, OldFormat);
        Assert.Equal(old, HashAfter(10, NeedsProbe.Without())); // só as quatro no catálogo
        Assert.NotEqual(old, HashAfter(10, null)); // com as de dentro
    }

    [Theory]
    [InlineData("safety")]
    [InlineData("belonging")]
    [InlineData("esteem")]
    [InlineData("purpose")]
    [InlineData("rest")]
    [InlineData("leisure")]
    public void Turning_one_inner_need_off_changes_the_hash(string id) =>
        Assert.NotEqual(HashAfter(5, null), HashAfter(5, NeedsProbe.Without(id)));

    [Fact]
    public void A_body_weight_of_one_is_the_old_world_and_another_weight_is_not()
    {
        static Action<JsonObject> Weight(double weight) => root =>
        {
            NeedsProbe.Without()(root);
            root[DefaultNeeds.Block]!["Needs"]!.AsArray().First(n => n!["Id"]!.ToString() == "sleep")!["Weight"] = weight;
        };
        string plain = HashAfter(15, OldFormat);
        Assert.Equal(plain, HashAfter(15, Weight(1)));
        Assert.NotEqual(plain, HashAfter(15, Weight(0.6)));
    }

    [Fact]
    public void Levels_survive_the_snapshot_and_the_world_goes_on_the_same()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3);
        clock.Run(world, 5 * world.Calendar.HoursPerDay);
        Assert.Contains(world.AliveNpcIndex.Alive, n => n.InnerNeeds is not null);
        Assert.DoesNotContain(world.AliveNpcIndex.Alive, n => n.InnerNeeds is not null && n.AgeYears(world.CurrentDate) < world.NeedsRules.Catalog!.MinAgeYears);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(world.NeedsRules.Catalog!.Needs.Count, copy.NeedsRules.Catalog!.Needs.Count);
        clock.Run(world, 72);
        clock.Run(copy, 72);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    private static JsonObject Behavior(Action<JsonArray> edit)
    {
        var root = new JsonObject
        {
            ["UrgencyThreshold"] = 70,
            ["MaxActionSelectionSteps"] = 10,
            ["HysteresisEnabled"] = true,
            ["ContinuityBonus"] = 5.0,
            ["HomelessSleepEfficiency"] = 0.5,
            ["MaxDurationHours"] = new JsonObject { ["Eat"] = 2, ["Sleep"] = 8, ["Work"] = 8, ["Socialize"] = 3, ["Travel"] = 6, ["Idle"] = 4, ["Buy"] = 2, ["UsePower"] = 1 },
            ["RoutineSlots"] = new JsonArray(),
            ["DefaultAction"] = "Idle",
        };
        DefaultNeeds.AddTo(root);
        edit(root[DefaultNeeds.Block]!["Needs"]!.AsArray());
        return root;
    }

    private static JsonNode Need(JsonArray needs, string id) => needs.First(n => n!["Id"]!.ToString() == id)!;

    [Fact]
    public void The_catalog_replaces_the_loose_fields()
    {
        var loaded = BehaviorScenarioLoader.Load(Behavior(n => Need(n, "thirst")["DecayPerHour"] = 4.5).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.Equal(4.5, loaded.Value!.NeedsRules.ThirstDecayPerHour);
        Assert.Equal(6, loaded.Value.NeedsRules.Catalog!.Tables.Count);
        Assert.Null(loaded.Value.NeedsRules.BodyWeights);
    }

    public static TheoryData<string, string> Broken() => new()
    {
        { "decay", "NeedCatalog.Needs[leisure].DecayPerHour" },
        { "weight", "NeedCatalog.Needs[safety].Weight" },
        { "repeated", "NeedCatalog.Needs[leisure].Id" },
        { "body-source", "NeedCatalog.Needs[hunger].SatisfiedBy" },
        { "nothing-fills", "NeedCatalog.Needs[rest].SatisfiedBy" },
        { "venue", "NeedCatalog.Needs[leisure].SatisfiedBy[0].Place" },
        { "place", "NeedCatalog.Needs[leisure].Places.Work" },
        { "joy", "NeedCatalog.Needs[leisure].Mood.Emotion" },
        { "amount", "NeedCatalog.Needs[belonging].SatisfiedBy[0].Amount" },
        { "unknown", "NeedCatalog" },
        { "conflict", "NeedCatalog.Needs[hunger].DecayPerHour" },
        { "missing-body", "SleepDecayPerHour" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_bad_catalog_names_the_field(string kind, string field)
    {
        var root = Behavior(needs =>
        {
            switch (kind)
            {
                case "decay": Need(needs, "leisure")["DecayPerHour"] = -1; break;
                case "weight": Need(needs, "safety")["Weight"] = 50; break;
                case "repeated": needs.Add(Need(needs, "leisure").DeepClone()); break;
                case "body-source": Need(needs, "hunger")["SatisfiedBy"]![0]!["Action"] = "Sleep"; break;
                case "nothing-fills": Need(needs, "rest")["SatisfiedBy"] = new JsonArray(new JsonObject { ["Action"] = "Work", ["PerHour"] = -4 }); break;
                case "venue": Need(needs, "leisure")["SatisfiedBy"]![0]!["Place"] = "Venue"; break;
                case "place": Need(needs, "leisure")["Places"]!["Work"] = 10; break;
                case "joy": Need(needs, "leisure")["Mood"]!["Emotion"] = "Joy"; break;
                case "amount": Need(needs, "belonging")["SatisfiedBy"]![0]!.AsObject().Remove("Amount"); break;
                case "unknown": Need(needs, "leisure")["Colour"] = "blue"; break;
                case "missing-body": needs.Remove(Need(needs, "sleep")); break;
            }
        });
        if (kind == "conflict") root["HungerDecayPerHour"] = 9.0;
        var loaded = BehaviorScenarioLoader.Load(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(field, loaded.Error);
    }

    [Fact]
    public void The_rate_table_adds_what_the_action_and_the_place_give()
    {
        var tables = BehaviorScenarioLoader.Load(Behavior(_ => { }).ToJsonString()).Value!.NeedsRules.Catalog!.Tables;
        int rest = Array.FindIndex(tables.Inner, n => n.Id == "rest"), leisure = Array.FindIndex(tables.Inner, n => n.Id == "leisure");
        int decay = NeedTables.Milli(-tables.Inner[rest].DecayPerHour);
        Assert.Equal(decay - 4000, tables.Rates(ActionType.Work, NeedPlace.Work)[rest]);
        Assert.Equal(decay + 4000, tables.Rates(ActionType.Idle, NeedPlace.Square)[rest]);
        Assert.Equal(decay + 7000, tables.Rates(ActionType.Idle, NeedPlace.FamilyHome)[rest]); // a casa com a família também é casa
        Assert.True(tables.Rates(ActionType.Idle, NeedPlace.Square)[leisure] > tables.Rates(ActionType.Idle, NeedPlace.Home)[leisure]);
        Assert.False(tables.PlaceMatters(ActionType.Travel) && tables.Rates(ActionType.Travel, NeedPlace.Elsewhere)[leisure] > 0);
    }

    /// <summary>O lazer não mata de fome: com o tédio sempre no zero e um maior puxão que o dado aceita por conversar e ficar à toa, a vila come e bebe como sempre
    /// (o corpo crítico passa na frente, <c>CriticalBodyOverridesLeisure</c>).</summary>
    [Fact]
    public void Endless_boredom_starves_nobody()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3, root =>
        {
            var leisure = Need(root[DefaultNeeds.Block]!["Needs"]!.AsArray(), "leisure");
            leisure["DecayPerHour"] = 100;
            leisure["Actions"] = new JsonObject { ["Socialize"] = 100, ["Idle"] = 100 };
        });
        int bored = 0, starved = 0;
        for (int day = 0; day < 40; day++)
        {
            clock.Run(world, world.Calendar.HoursPerDay);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.InnerNeeds is { } inner && inner.Values[world.NeedsRules.Catalog!.Tables.Count - 1] < 1000) bored++;
                if (npc.HungerZeroSinceTick is { } since && world.CurrentDate.TotalHours - since > 3 * world.Calendar.HoursPerDay) starved++;
            }
        }
        Assert.True(bored > 0);
        Assert.Equal(0, starved);
        Assert.DoesNotContain(world.Facts, f => f.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration);
    }

    /// <summary>O motor não conhece necessidade pelo nome: a estação declara outras, com o próprio lugar de lazer, e elas andam no gate.</summary>
    [Fact]
    public void The_space_station_runs_with_needs_of_its_own()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "test-scifi.json")));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = (loaded.Value.World, loaded.Value.Clock);
        var station = world.NeedsRules.Catalog!.Tables;
        var town = BehaviorScenarioLoader.Load(Behavior(_ => { }).ToJsonString()).Value!.NeedsRules.Catalog!.Tables;
        Assert.Empty(station.Inner.Select(n => n.Id).Intersect(town.Inner.Select(n => n.Id)));
        Assert.True(station.HasVenues);
        clock.Run(world, 10 * world.Calendar.HoursPerDay);
        for (int need = 0; need < station.Inner.Length; need++)
            Assert.True(world.AliveNpcIndex.Alive.Where(n => n.InnerNeeds is not null).Select(n => n.InnerNeeds!.Values[need]).Distinct().Count() > 1,
                $"{station.Inner[need].Id}: todos no mesmo nível, ninguém viveu nada diferente");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "scenarios", "test-scifi.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
