using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: o mundo já nasce com quem tem poder e com o objeto que dá poder, e o poder e a forma têm nome.</summary>
public sealed class PowerAtCreationTests
{
    private const string Ring = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }], "
        + "\"Powers\": [\"dom\"], \"LifeHours\": 5000 }] }";

    private static readonly string Two = Power("cura", "\"npc.health:5\"", costs: "\"energy.spend:10\"", extra: "\"Energy\": { \"Max\": 100, \"Start\": 0.5 }, \"Cast\": { \"CooldownMs\": 9000 }") + "," + Power("dom");

    private static JsonObject Scenario(string? anaPowers, string descriptors, bool enabled = true, string block = "", int population = 0)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir.FullName, "scenarios", "default.json")))!.AsObject();
        root["InitialPopulation"] = population;
        root["AuthoredHouseholds"] = new JsonArray(Family(anaPowers));
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": {{(enabled ? "true" : "false")}}, "Descriptors": [{{descriptors}}]{{(block.Length > 0 ? ", " + block : "")}} }""");
        return root;
    }

    private static JsonObject Family(string? anaPowers)
    {
        var family = JsonNode.Parse("""
            {"Members":[{"Name":"Beto","Sex":"Male","AgeYears":36,"ProfessionId":2,"Spouse":1},{"Name":"Ana","Sex":"Female","AgeYears":34,"ProfessionId":1,"Spouse":0}]}
            """)!.AsObject();
        if (anaPowers is not null) family["Members"]![1]!["Powers"] = JsonNode.Parse(anaPowers);
        return family;
    }

    private static (WorldState World, WorldClock Clock) Load(JsonObject scenario)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(scenario.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static Npc Named(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    [Fact]
    public void Who_the_scenario_endows_has_the_power_before_the_first_instant_and_uses_it_as_player_or_npc()
    {
        var results = new List<string>();
        foreach (bool player in new[] { true, false })
        {
            var (world, _) = Load(Scenario("[\"cura\"]", Two));
            world.UsePlayers(PlayerRules.Default);
            var ana = Named(world, "Ana");
            Assert.Equal(["cura"], world.CarrierOf(ana.Id)!.PowerIds);
            Assert.True(world.CarrierOf(ana.Id)!.IsManifested);
            Assert.Null(world.CarrierOf(Named(world, "Beto").Id));
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            var service = new PlayerService(new AllEvents());
            if (player) Assert.True(service.Incarnate(world, ana.Id, "alan", PossessionMode.Full).IsSuccess);
            ana.SetHealth(50);
            var used = player ? service.UsePower(world, "alan", "cura", null, null, null) : PowerCommands.Use(world, ctx, ana, "cura", null, null);
            Assert.Equal((55, 40_000L), (ana.Health, PowerEnergy.NowMilli(world, world.CarrierOf(ana.Id)!)));
            results.Add($"{used.Error}|{JsonSerializer.Serialize(used.IsSuccess ? used.Value : null)}|{JsonSerializer.Serialize(world.CarrierOf(ana.Id)!.Runtime)}");
        }
        Assert.Equal(results[0], results[1]);
        Assert.Contains("\"Applied\":true", results[0], StringComparison.Ordinal);
    }

    /// <summary>O objeto de vários poderes registra cada um e manifesta a pessoa uma vez só; quem já era manifestado não se manifesta de novo.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Who_is_born_with_an_object_of_many_powers_manifests_once_and_only_if_it_had_not(bool already, int manifested)
    {
        string many = Ring.Replace("[\"dom\"]", "[\"dom\", \"eco\", \"giro\"]", StringComparison.Ordinal)
            + ", \"CulturalResponses\": [{ \"CultureId\": 1, \"Manifestation\": \"brilho\", \"Response\": \"olham\", \"Reaction\": \"awe:40\" }]";
        string powers = Two + "," + Power("eco", extra: "\"Manifestations\": [\"brilho\"]") + "," + Power("giro");
        long bearer = Assert.Single(Load(Scenario(null, powers, block: many)).World.PowerOrigins!.Artifacts).BearerId;
        var root = Scenario(null, powers, block: many);
        if (already)
            foreach (var member in root["AuthoredHouseholds"]![0]!["Members"]!.AsArray()) member!["Powers"] = new JsonArray("cura");
        var (world, _) = Load(root);
        Assert.Equal(bearer, Assert.Single(world.PowerOrigins!.Artifacts).BearerId);
        var sink = new AllEvents();
        new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: PowerArena.Load(powers, many)), sink: sink).Run(world, 3);
        Assert.Equal(["dom", "eco", "giro"], sink.Events.Where(e => e.Kind == WorldEventKind.ExtraordinaryAcquired && e.Payload.StartsWith($"{bearer}|", StringComparison.Ordinal))
            .Select(e => e.Payload.Split('|')[1]).Order(StringComparer.Ordinal));
        Assert.Equal(manifested, sink.Events.Count(e => e.Kind == WorldEventKind.ExtraordinaryManifested && e.Payload.StartsWith($"{bearer}|", StringComparison.Ordinal)));
        Assert.Equal(manifested, sink.Events.Count(e => e.Kind == WorldEventKind.ExtraordinaryCulturalReaction && e.Payload.StartsWith($"{bearer}|", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_endowed_keeps_what_the_genes_give_too()
    {
        var (world, _) = Load(Scenario("[\"cura\"]", Two, block: "\"Prevalence\": 1", population: 10));
        var born = world.ExtraordinaryCarriers.Where(c => c.CarrierId != Named(world, "Ana").Id).SelectMany(c => c.PowerIds).ToHashSet();
        Assert.NotEmpty(born);
        var ana = world.CarrierOf(Named(world, "Ana").Id)!.PowerIds;
        var (control, _) = Load(Scenario(null, Two, block: "\"Prevalence\": 1", population: 10));
        var genes = control.CarrierOf(Named(control, "Ana").Id)?.PowerIds ?? [];
        Assert.Equal(genes.Append("cura").Distinct().Order(StringComparer.Ordinal), ana);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_object_that_gives_power_is_in_the_world_and_with_its_bearer_from_the_start(bool scenario)
    {
        var (world, clock) = scenario ? Load(Scenario(null, Two, block: Ring)) : ScenarioRunner.Create(3, 40, extraordinary: PowerArena.Load(Two, Ring));
        var state = Assert.Single(world.PowerOrigins!.Artifacts);
        Assert.True(state.Bonded);
        Assert.Equal(["dom"], world.CarrierOf(new NpcId(state.BearerId))!.PowerIds);
        clock.Run(world, 3);
        Assert.Equal(state, Assert.Single(world.PowerOrigins!.Artifacts), (a, b) => (a!.ItemId, a.BearerId) == (b!.ItemId, b.BearerId)); // não é posto de novo
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_is_born_with_the_object_has_the_acquisition_in_the_history_once_even_if_saved_before_the_first_step(bool saved)
    {
        var (world, _) = Load(Scenario(null, Two, block: Ring));
        if (saved) world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var sink = new AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: PowerArena.Load(Two, Ring)), sink: sink);
        clock.Run(world, 3);
        long bearer = Assert.Single(world.PowerOrigins!.Artifacts).BearerId;
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryAcquired && e.Payload == $"{bearer}|dom|artifact:aro");
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryManifested && e.Payload.StartsWith($"{bearer}|dom|", StringComparison.Ordinal));
    }

    [Fact]
    public void With_powers_off_or_no_power_listed_the_world_is_the_same_as_without_the_field()
    {
        string Hash(JsonObject scenario)
        {
            var (world, clock) = Load(scenario);
            string born = WorldSnapshot.CanonicalHash(world);
            clock.Run(world, 24);
            return born + WorldSnapshot.CanonicalHash(world);
        }

        Assert.Equal(Hash(Scenario(null, Two, enabled: false, block: Ring)), Hash(Scenario("[\"cura\"]", Two, enabled: false, block: Ring)));
        Assert.Equal(Hash(Scenario(null, Two)), Hash(Scenario("[]", Two)));
    }

    [Theory]
    [InlineData("[\"nenhum\"]", "Members[1].Powers: poder ausente em Extraordinary.Descriptors[]: \"nenhum\"")]
    [InlineData("[3]", "Members[1].Powers: poder ausente em Extraordinary.Descriptors[]: 3")]
    [InlineData("\"cura\"", "Members[1].Powers: precisa ser uma lista")]
    public void A_wrong_list_is_refused_by_the_field(string powers, string error)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(powers, Two).ToJsonString());
        Assert.Contains(error, loaded.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_family_that_arrives_in_the_running_world_brings_its_powers_and_the_log_says_from_where()
    {
        var (world, _) = ScenarioRunner.Create(3, 40, extraordinary: PowerArena.Load(Two));
        var sink = new AllEvents();
        var created = WorldAuthoringCommands.CreateHousehold(world, new TickContext(world, world.Rng, world.Scheduler, sink), Family("[\"cura\", \"dom\"]"));
        Assert.True(created.IsSuccess, created.Error);
        Assert.Equal(["cura", "dom"], world.CarrierOf(new NpcId(created.Value!.NpcIds[1]))!.PowerIds);
        Assert.Null(world.CarrierOf(new NpcId(created.Value.NpcIds[0])));
        var arrival = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.AuthoredImmigration);
        Assert.Equal(2, sink.Events.Count(e => e.Kind == WorldEventKind.ExtraordinaryAcquired && e.CauseEventId == arrival.EventId));
    }

    [Fact]
    public void A_family_with_powers_is_refused_whole_where_powers_are_off()
    {
        var (world, _) = ScenarioRunner.Create(3, 40, extraordinary: PowerArena.Load(Two) with { Enabled = false });
        string before = WorldSnapshot.CanonicalHash(world);
        var created = WorldAuthoringCommands.CreateHousehold(world, new TickContext(world, world.Rng, world.Scheduler), Family("[\"cura\"]"));
        Assert.Contains("Powers", created.Error, StringComparison.Ordinal);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public void The_player_reads_the_name_of_the_power_and_of_the_form()
    {
        var a = Of(3, Power("luz", extra: "\"Name\": \"Luz da manhã\", \"Forms\": [ { \"Id\": \"dourada\", \"Name\": \"Forma dourada\" }, { \"Id\": \"outra\" } ]") + "," + Power("dom"), "luz");
        var view = a.Service.Powers(a.World, "alan")!;
        Assert.Equal("Luz da manhã", Assert.Single(view.Powers).Name);
        Assert.Equal(["Forma dourada", null], view.Forms.Select(f => f.Name));
        Assert.Equal(1, JsonSerializer.Serialize(view.Forms).Split("\"Name\"").Length - 1); // sem nome, o campo não sai
        Assert.Contains("Extraordinary.Descriptors[x].Name", LoadError(Power("x", extra: "\"Name\": \" \"")), StringComparison.Ordinal);
        Assert.Contains("Forms[f].Name", LoadError(Power("x", extra: "\"Forms\": [ { \"Id\": \"f\", \"Name\": 3 } ]")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_player_reads_how_far_the_blast_reaches_and_how_high_the_flight_goes()
    {
        var a = Of(3, Power("x", "\"combat.burst:fogo:4:15:10\", \"movement.ascend:30:10:5\""), "x");
        var view = Assert.Single(PowersView.Of(a.World, a.Ctx, a.Hero).Powers);
        Assert.Equal((4.0, 30.0), (view.RadiusM, view.MaxHeightM));
        var plain = Of(3, Power("x", "\"combat.beam:fogo:25:10\""), "x");
        view = Assert.Single(PowersView.Of(plain.World, plain.Ctx, plain.Hero).Powers);
        Assert.Equal((null, null), (view.RadiusM, view.MaxHeightM));
    }
}
