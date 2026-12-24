using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#175: abrir um mundo da época da tecnologia por cidade não apaga nada dele: o que não vale mais fica guardado, no lugar que tinha.</summary>
public class LegacyTechnologyTests
{
    private static readonly CityId City = new(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11));

    /// <summary>Um mundo como se gravava então, com cada coisa que a conversão tira no meio das que ficam.</summary>
    private static JsonObject OldTree(params string[] benches)
    {
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 12);
        clock.Run(world, 24);
        world.UseInvention(world.InventionRules, new InventionLedger
        {
            Prototypes = benches.Length == 0 ? null : [.. benches.Select((payload, i) => new PrototypeWork { NpcId = i + 1, Payload = payload, City = City.Value })],
        });
        var tree = SnapshotTree(world);
        tree.Remove("PavingRules");
        tree["EmergenceRules"] = JsonNode.Parse("""{"Enabled":true,"AxisNames":["pace","load","reach"],"AxisMax":7,"MinSkill":20,"SpreadAffinity":10}""");
        static JsonNode Row<T>(T row) => JsonSerializer.SerializeToNode(row, WorldSnapshot.SnapshotJsonOptions)!;
        static JsonNode Technology(string category) => Row(new Technology(new CultureId(1), category, new TechnologyVector([1, 2, 3]), 3, City, null, [City]));
        tree["Technologies"] = new JsonArray(Technology("mobility"), Technology("paving"), Technology("mobility"));
        var events = tree["PendingEvents"]!.AsArray();
        static JsonNode Event(long id, string payload, string system = "tech-discovery") => Row(new ScheduledEvent(id, 900L * WorldMillis.PerHour, system, payload));
        events.Add(Event(900_000, "fica", "outro-sistema"));
        events.Add(Event(900_001, "M|cidade|1,2,3|0"));
        events.Add(Event(900_002, "paving|cidade|2"));
        events.Add(Event(900_003, "M|cidade|3,2,1|0"));
        return tree;
    }

    private static JsonObject SnapshotTree(WorldState world) =>
        LivingWorld.Simulation.Snapshot.SnapshotStringInterning.Resolve(JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject());

    /// <param name="benches">Quem estava montando o quê: "M" é a mobilidade antiga, "D" um design.</param>
    /// <param name="left">Quantas bancadas ficam.</param>
    [Theory]
    [InlineData("", 0)]
    [InlineData("M|cidade|1,2,3|0", 0)]
    [InlineData("M|cidade|1,2,3|0;D|1;M|cidade|3,2,1|0", 1)]
    public void Old_world_opens_without_the_old_mobility_and_can_be_put_back_as_it_was(string benches, int left)
    {
        var old = OldTree(benches.Split(';', StringSplitOptions.RemoveEmptyEntries));
        string saved = LegacyTechnology.SavedHashOf(old)!;

        var world = WorldSnapshot.Deserialize(old.ToJsonString());

        Assert.Equal("paving", Assert.Single(world.Technologies).Category);
        var pending = world.Scheduler.Snapshot();
        Assert.DoesNotContain(pending, e => e.SystemName == "tech-discovery");
        Assert.Single(pending, e => e.SystemName == "outro-sistema");
        Assert.Single(pending, e => e.SystemName == LivingWorld.Simulation.Cities.Streets.PavingTechniqueSystem.SystemName);
        Assert.Equal(left, world.Invention!.Prototypes?.Count ?? 0);
        Assert.Equal(saved, OldSaves.HashBeforeConversion(world));
    }

    [Fact]
    public void What_was_kept_goes_from_one_save_to_the_next_and_a_new_world_has_none()
    {
        var world = WorldSnapshot.Deserialize(OldTree().ToJsonString());
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.NotNull(world.LegacyCityTechnology);
        Assert.Equal(world.LegacyCityTechnology, again.LegacyCityTechnology);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        Assert.DoesNotContain("LegacyCityTechnology", WorldSnapshot.Serialize(ScenarioRunner.Create(1, initialPopulation: 4).World));
    }
}
