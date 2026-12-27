using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1150: a bexiga presa e a falta de banho não tiram mais saúde por hora (gente parada ficava dias com a saúde no zero); quem vive assim corre um risco a mais de adoecer. E, no passo de uma
/// hora, a ida ao vaso cabe no meio da hora: ninguém fica a dez metros do banheiro com a bexiga em zero.</summary>
public class Neglect1150Tests
{
    private static JsonObject Catalog() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();

    private static (WorldState World, WorldClock Clock) Load(Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>Só o descuido adoece: sem o ambiente e com as taxas do teste.</summary>
    private static Action<JsonObject> Only(double perYear) => root =>
    {
        var block = Catalog()["Illness"]!.DeepClone().AsObject();
        foreach (var p in block["profiles"]!.AsArray())
        {
            p!["ambient"] = new JsonArray(new JsonArray(0, 0));
            if (p["neglect"] is JsonObject n) foreach (var need in n.Select(kv => kv.Key).ToList()) n[need] = perYear;
        }

        root["Illness"] = block;
    };

    /// <summary>Um ano de horas com a necessidade presa num nível: quantas vezes adoeceu e de quê (cada caso sara na hora, sem imunidade).</summary>
    private static List<string> Year(string need, double level, double perYear)
    {
        var (world, _) = Load(Only(perYear));
        var npc = world.Npcs.First(n => n.IsAlive);
        var ctx = Ctx(world);
        var caught = new List<string>();
        long from = Now(world) + WorldMillis.PerHour;
        for (long h = 0; h < world.Calendar.HoursPerYear; h++)
        {
            long ms = from + h * WorldMillis.PerHour;
            foreach (var id in new[] { "bladder", "hygiene" }) npc.SetExtraNeed(id, new LazyNeed(id == need ? level : 100, ms, 0));
            Illness.Hourly(world, ctx, npc, ms);
            if (Illness.CaseOf(world, npc) is not { } c) continue;
            Assert.Equal("neglect", c.Via);
            caught.Add(c.Profile);
            world.Illness!.Cases.Remove(c);
            npc.SetSymptoms(null);
        }

        return caught;
    }

    [Theory]
    [InlineData("bladder", "urinary")]
    [InlineData("hygiene", "cold,gastro")]
    public void Living_neglected_makes_a_person_sick_at_the_yearly_rate_of_the_data_and_a_cared_body_never(string need, string profiles)
    {
        var caught = Year(need, level: 0, perYear: 40);
        var expected = profiles.Split(',');
        Assert.Equal(expected, caught.Distinct().Order());
        Assert.InRange(caught.Count, 40 * expected.Length * 0.6, 40 * expected.Length * 1.4);
        Assert.Empty(Year(need, level: 30, perYear: 40));
        Assert.Empty(Year(need, level: 0, perYear: 0));
    }

    [Fact]
    public void The_hour_of_a_full_bladder_and_a_dirty_body_takes_no_health()
    {
        var (world, _) = Load();
        var npc = world.Npcs.First(n => n.IsAlive);
        npc.SetHealth(80);
        npc.SetCurrentActionAtMs(ActionType.Sleep, Now(world)); // dormindo, ninguém vai ao vaso no meio da hora
        foreach (var id in new[] { "bladder", "hygiene" }) npc.SetExtraNeed(id, new LazyNeed(0, Now(world), 0));
        HomeLife.Hourly(world, npc, Now(world));
        Assert.Equal(80, npc.Health);
        Assert.Equal(6, HomeLife.HealthLine(world, "bladder")); // segue contando como dano: o corpo volta para casa, o aviso diz que já faz mal
    }

    public enum Scene { AwakeAtHome, Asleep, NotYet, NoToilet, PlayerDecides, FineStep, OlderData }

    [Theory]
    [InlineData(Scene.AwakeAtHome, true)]
    [InlineData(Scene.Asleep, false)]
    [InlineData(Scene.NotYet, false)]
    [InlineData(Scene.NoToilet, false)]
    [InlineData(Scene.PlayerDecides, false)]
    [InlineData(Scene.FineStep, false)]
    [InlineData(Scene.OlderData, false)]
    public void In_the_hour_step_a_pressing_bladder_is_served_at_home_in_the_middle_of_the_hour(Scene scene, bool goes)
    {
        var (world, clock) = Load(root =>
        {
            if (scene != Scene.OlderData) return; // o mundo gravado antes: sem o campo, um cuidado por hora
            root["NeedCritical"] = Catalog()["NeedCritical"]!.DeepClone();
            Assert.True(root["NeedCritical"]!["interrupt"]!.AsObject().Remove("midHour"));
        });
        var npc = world.Npcs.First(n => n.IsAlive && HomeLife.HomeServes(world, n, "bladder"));
        npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, 0);
        npc.SetCurrentActionAtMs(scene == Scene.Asleep ? ActionType.Sleep : ActionType.Idle, Now(world));
        if (scene == Scene.NoToilet) world.FindHousehold(npc.Household!.Value)!.Evict(world.CurrentDate.TotalHours);
        if (scene == Scene.PlayerDecides)
        {
            Assert.True(new PlayerService(new AllEvents()).Incarnate(world, npc.Id, "alan", PossessionMode.Full).IsSuccess);
            CriticalNeeds.SetFreeWill(world, npc, false);
        }

        if (scene == Scene.FineStep)
        {
            Assert.True(new PlayerService(new AllEvents()).SetTickDelta(world, "alan", 500).IsSuccess);
            clock.Tick(world, 500);
            npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
        }

        double before = scene == Scene.NotYet ? 60 : 20;
        npc.SetExtraNeed("bladder", new LazyNeed(before, Now(world), 0));
        HomeLife.Hourly(world, npc, Now(world));
        double after = HomeLife.Value(world, npc, "bladder", Now(world))!.Value;
        if (goes) Assert.True(after > 90, $"bexiga em {after}");
        else Assert.Equal(before, after, 6);
    }

    /// <summary>A cena da issue: um bairro do menu de hora em hora. Antes, a saúde ficava em 0 ou 1 em 22% das horas e a bexiga abaixo de 6 em 6%.</summary>
    [Theory]
    [InlineData("campina-do-poente", 694)]
    [InlineData("altos-do-varal", 11)]
    public void A_menu_town_run_by_the_hour_keeps_its_people_healthy(string period, ulong seed)
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(scenarios, "periods", period + ".json")))!.AsObject();
        root["Seed"] = seed;
        var ids = root["Packs"]?.AsArray().Select(x => x!.GetValue<string>()).ToArray() ?? [];
        root.Remove("Packs");
        string json = root.ToJsonString();
        foreach (var id in ids)
            json = LivingWorld.Simulation.Packs.WorldPackMerger.Apply(json, [LivingWorld.Simulation.Packs.WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!]).Value!.Json;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(json).Value;
        long hours = 0, limit = 0, full = 0;
        for (int h = 0; h < 30 * 24; h++)
        {
            clock.Tick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                hours++;
                if (npc.Health <= 1) limit++;
                if (HomeLife.Value(world, npc, "bladder", Now(world)) < 6) full++;
            }
        }

        Assert.True(limit <= hours * 0.001, $"saúde no limite em {limit} de {hours} horas");
        Assert.True(full <= hours * 0.02, $"bexiga no fim em {full} de {hours} horas");
    }

    [Theory]
    [InlineData("""{ "nada": 1 }""", "Illness.profiles[0].neglect.nada")]
    [InlineData("""{ "bladder": 51 }""", "Illness.profiles[0].neglect.bladder")]
    [InlineData("[1]", "Illness.profiles[0].neglect")]
    public void A_wrong_neglect_is_refused_with_its_path(string neglect, string path)
    {
        var root = SandboxFixtures.Parse();
        var block = Catalog()["Illness"]!.DeepClone().AsObject();
        block["profiles"]![0]!["neglect"] = JsonNode.Parse(neglect);
        root["Illness"] = block;
        Assert.Contains(path, ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void A_mid_hour_that_is_not_a_boolean_is_refused()
    {
        var root = SandboxFixtures.Parse();
        root["NeedCritical"] = Catalog()["NeedCritical"]!.DeepClone();
        root["NeedCritical"]!["interrupt"]!["midHour"] = "sim";
        Assert.Contains("NeedCritical.interrupt.midHour", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void The_sickness_effect_takes_no_magnitude()
    {
        var needs = Catalog()["Needs"]!.DeepClone().AsArray();
        var sickness = needs.Single(n => (string)n!["id"]! == "bladder")!["effects"]!.AsArray().Single(e => (string)e!["target"]! == "sickness")!;
        Assert.True(HomeLifeLoader.ParseNeeds(needs.DeepClone()).IsSuccess);
        sickness["perHour"] = -2;
        Assert.Contains("effects[1].perHour", HomeLifeLoader.ParseNeeds(needs).Error);
    }
}
