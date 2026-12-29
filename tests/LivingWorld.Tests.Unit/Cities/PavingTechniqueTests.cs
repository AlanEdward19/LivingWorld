using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#175: a técnica de calçar sem o sistema de tecnologia antigo: quem adota, para onde passa, o bloco do cenário e os mundos salvos
/// de antes.</summary>
public class PavingTechniqueTests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new BufferingWorldEventSink());

    [Fact]
    public void A_trial_that_ends_after_the_merge_is_adopted_by_the_absorbing_city_but_originates_in_the_daughter()
    {
        var (world, _) = ScenarioRunner.Create(6, pavingRules: PavingRules.Default);
        var mother = world.ActiveCities().First();
        var daughter = new City(world.NextCityId(), new CellCoord(mother.Location.X + 5, mother.Location.Y), 1, mother.Id, AggregatePopulationPool.Empty);
        world.AddCity(daughter);
        daughter.MarkMergedInto(mother.Id);

        new PavingTechniqueSystem().HandleEvent(world, Ctx(world),
            new ScheduledEvent(1, 1, PavingTechniqueSystem.SystemName, $"paving|{daughter.Id.Value}|1|5.5.5"));

        var tech = Assert.Single(world.Technologies);
        Assert.Equal([mother.Id], tech.AdoptedBy);
        Assert.Equal(daughter.Id, tech.OriginCity);
    }

    [Fact]
    public void The_technique_spreads_to_a_city_of_the_same_culture_through_a_strong_tie()
    {
        var (world, clock) = ScenarioRunner.Create(8, initialPopulation: 0, pavingRules: PavingRules.Default,
            climateRules: LivingWorld.Domain.Climate.ClimateRules.Default with { Weather = null }); // sem tempo: ninguém morre de frio no meio
        var home = world.ActiveCities().First();
        var other = new City(world.NextCityId(), new CellCoord(8, 8), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(other);
        var a = NewNpc(world, home.Id);
        var b = NewNpc(world, other.Id);
        world.AddTechnology(new Technology(a.Culture, PavingTechnique.Category, new TechnologyVector([4, 4, 4]), 0, home.Id, null, [home.Id]));

        clock.Run(world, world.Calendar.HoursPerYear + 1);
        Assert.Single(world.Technologies[0].AdoptedBy); // sem vínculo, não passa

        world.GetOrCreateRelationship(new RelationshipKey(b.Id, a.Id), 0).CopyAxesFrom(Relationship.FromAxes(60, 60, 0, 0, 0));
        clock.Run(world, world.Calendar.HoursPerYear);

        Assert.Contains(other.Id, world.Technologies[0].AdoptedBy);
    }

    private static Npc NewNpc(WorldState world, CityId city)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "n", Sex.Male, WorldDate.Epoch(world.Calendar).AddYears(-30), new CultureId(1),
            new CellCoord(1, 1), motherId: null, fatherId: null, household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: new ProfessionType(1), currentLocation: new CellCoord(1, 1), wallet: new Money(0), city: city);
        world.AddNpc(npc);
        return npc;
    }

    private static string DefaultScenarioWith(string? key, string? block)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "scenarios", "default.json"))) dir = dir.Parent;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "scenarios", "default.json")))!.AsObject();
        root.Remove("Paving");
        if (key is not null) root[key] = JsonNode.Parse(block!);
        return root.ToJsonString();
    }

    [Fact]
    public void The_scenario_block_reaches_the_world_and_absent_nobody_discovers()
    {
        var with = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith("Paving", """{ "Enabled": true, "MinSkill": 35, "AxisMax": 5 }"""));
        var without = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith(null, null));

        Assert.True(with.IsSuccess, with.Error);
        Assert.Equal(new PavingRules(true, 5, 35), with.Value.World.PavingRules);
        Assert.True(without.IsSuccess, without.Error);
        Assert.False(without.Value.World.PavingRules.Enabled);
    }

    [Fact]
    public void An_old_scenario_with_the_emergence_block_still_opens_and_keeps_only_the_paving()
    {
        var old = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith("Emergence",
            """{ "Enabled": true, "AxisNames": ["pace", "load"], "AxisMax": 5, "NoveltyThreshold": 2, "PrototypeResourceCost": 7 }"""));

        Assert.True(old.IsSuccess, old.Error);
        Assert.Equal(new PavingRules(true, 5), old.Value.World.PavingRules);
    }

    [Theory]
    [InlineData("Paving", """{ "MinSkill": 3 }""", "Paving.Enabled")]
    [InlineData("Paving", """{ "Enabled": true, "AxisMax": 0 }""", "Paving.AxisMax")]
    [InlineData("Paving", """{ "Enabled": true, "AxisMax": "alto" }""", "AxisMax")]
    [InlineData("Paving", """{ "Enabled": true, "Passo": 5 }""", "Passo")]
    [InlineData("Emergence", """{ "AxisNames": ["pace"] }""", "Emergence.Enabled")]
    public void An_invalid_block_is_rejected_naming_the_field(string key, string block, string field)
    {
        var result = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith(key, block));

        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_world_saved_with_the_old_technology_opens_without_the_mobility_and_with_the_paving()
    {
        var (world, clock) = ScenarioRunner.Create(4, pavingRules: PavingRules.Default);
        clock.Run(world, 24);
        var city = world.ActiveCities().First().Id;
        var culture = world.Npcs.First().Culture;
        world.AddTechnology(new Technology(culture, "mobility", new TechnologyVector([7, 2, 3]), 5, city, null, [city]));
        world.AddTechnology(new Technology(culture, PavingTechnique.Category, new TechnologyVector([3, 6, 3]), 9, city, null, [city]));
        world.Scheduler.Schedule(new ScheduledEvent(world.NextEventIdAndAdvance(), WorldMillis.FromHours(500), "tech-discovery", $"{city.Value}|1|5.5.5"));
        world.Scheduler.Schedule(new ScheduledEvent(world.NextEventIdAndAdvance(), WorldMillis.FromHours(500), "tech-discovery", $"paving|{city.Value}|1|5.5.5"));
        var maker = world.Npcs.First(n => n.IsAlive).Id.Value;
        world.Invention!.Prototypes = [new() { NpcId = maker, Payload = $"M|{maker}|{city.Value}|1|5.5.5", City = city.Value, Steps = [new("montar", 1, 1, true, 600)] }]; // #196
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        node.Remove("PavingRules");
        node["EmergenceRules"] = JsonNode.Parse("""{ "Enabled": true, "AxisNames": ["pace", "load", "reach"], "AxisMax": 7, "MinSkill": 25, "SpreadAffinity": 10 }""");

        var opened = WorldSnapshot.Deserialize(node.ToJsonString());

        Assert.Equal(new PavingRules(true, 7, 25, 10), opened.PavingRules);
        Assert.Equal(PavingTechnique.Category, Assert.Single(opened.Technologies).Category);
        var pending = Assert.Single(opened.Scheduler.Snapshot(), e => e.Payload?.Contains("5.5.5") == true);
        Assert.Equal(PavingTechniqueSystem.SystemName, pending.SystemName);
        Assert.Null(opened.Invention!.Prototypes);
        ScenarioRunner.Create(4).Clock.Run(opened, 600); // e segue vivo
        Assert.Contains(opened.Npcs, n => n.IsAlive);
    }
}
