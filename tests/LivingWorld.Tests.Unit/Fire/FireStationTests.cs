using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#748: os bombeiros são quem está de turno no quartel; a água deles só começa quando chegam.</summary>
public class FireStationTests
{
    private const int Step = 5 * 60_000;

    private static FireRules Rules(int? station) => FireWorlds.Quiet with
    {
        MaxCrew = 0, // ninguém mais apaga: só se mede a mangueira
        SpreadPerStep = 0,
        Brigade = new FireBrigade(10, 1000) { Station = station, Crew = 2, TurnoutSeconds = 60 },
    };

    /// <summary>A vila às dez da manhã, com um lugar de trabalho a fazer de quartel e gente trabalhando nele.</summary>
    private static (FireWorlds V, Workplace Station, List<Npc> OnDuty, Building House) Morning(bool station = true)
    {
        var v = new FireWorlds(rules: Rules(null), hours: 24 * 2 + 10);
        var world = v.World;
        var place = world.Workplaces.Where(w => !w.Closed).OrderByDescending(w => OnDuty(world, w).Count).ThenBy(w => w.Id.Value).First();
        world.UseFire(Rules(station ? place.LocationType.Id : 999));
        var duty = OnDuty(world, place);
        Assert.NotEmpty(duty);
        var house = world.Buildings.Where(b => b.UnderWork is null && b.Position is not null && world.Workplaces.All(w => w.Building != b.Id))
            .OrderByDescending(b => Math.Abs(b.Position!.Value.X - place.Location.X) + Math.Abs(b.Position.Value.Y - place.Location.Y)).ThenBy(b => b.Id.Value).First();
        return (v, place, duty, house);
    }

    private static List<Npc> OnDuty(WorldState world, Workplace place) =>
        [.. place.Employees.Select(world.FindNpc).OfType<Npc>().Where(n => n.CurrentAction == ActionType.Work && n.CurrentLocation == place.Location && FireCrew.CanFight(world, world.FireRules!, n) && !FireCrew.Bound(world, n))];

    [Fact]
    public void Those_on_duty_leave_the_station_walk_to_the_fire_and_only_then_the_water_starts()
    {
        var (v, station, duty, house) = Morning();
        var world = v.World;
        var rules = world.FireRules!;
        var fire = Fires.IgniteBuilding(world, v.Ctx, "cozinha", house, 500)!;
        fire.NoticedMs = v.Ctx.CurrentMs;
        v.Clock.Tick(world, Step);

        var hands = fire.Crew.Where(h => h.Brigade).ToList();
        Assert.InRange(hands.Count, 1, Math.Min(2, duty.Count));
        foreach (var hand in hands)
        {
            var npc = world.FindNpc(new NpcId(hand.Npc))!;
            Assert.Contains(npc, duty);
            Assert.True(FireStation.OnCall(world, npc));
            Assert.True(hand.ArrivesMs > fire.NoticedMs + 60_000, "vestir-se e andar levam tempo");
        }

        long first = hands.Min(h => h.ArrivesMs), last = hands.Max(h => h.ArrivesMs);
        Assert.Equal(0, FireCrew.Douse(world, rules, fire, null, new FireCrowd(world), first - 1));
        Assert.True(FireCrew.Douse(world, rules, fire, null, new FireCrowd(world), last + Step) > 0);

        for (int i = 0; i < 60 && world.Fire!.Burning; i++) v.Clock.Tick(world, Step);
        Assert.False(world.Fire!.Burning);
        Assert.DoesNotContain(duty, n => n.IsAlive && Fires.Holds(n)); // acabou: cada um volta à vida dele
    }

    [Fact]
    public void A_town_without_a_station_has_no_firefighters_however_long_it_burns()
    {
        var (v, _, _, house) = Morning(station: false);
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 500)!;
        fire.NoticedMs = v.Ctx.CurrentMs;
        for (int i = 0; i < 6; i++) v.Clock.Tick(v.World, Step);
        Assert.DoesNotContain(fire.Crew, h => h.Brigade);
        Assert.Equal(0, FireCrew.Douse(v.World, v.World.FireRules!, fire, null, new FireCrowd(v.World), v.Ctx.CurrentMs + 60 * Step));
    }

    [Fact]
    public void The_station_of_another_town_does_not_come()
    {
        var (v, station, _, house) = Morning();
        var world = v.World;
        station.JoinCity(world.NextCityId());
        var fire = Fires.IgniteBuilding(world, v.Ctx, "cozinha", house, 500)!;
        fire.NoticedMs = v.Ctx.CurrentMs;
        v.Clock.Tick(world, Step);
        Assert.DoesNotContain(fire.Crew, h => h.Brigade);
    }

    /// <summary>A turma nova já está no quartel antes da hora do turno: a hora cheia não a tira do fogo, e o turno começa lá.</summary>
    [Fact]
    public void A_fire_before_the_shift_keeps_the_crew_and_the_shift_starts_there()
    {
        string json = PeriodPacks.Split(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "bairro-das-horas.json"))).Value.Json;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(json).Value;
        world.UseFire(world.FireRules! with { Causes = [.. world.FireRules.Causes.Select(c => c with { Rate = 0 })], BurnPmPerStep = 1, SpreadPerStep = 0, MaxCrew = 0, HelperHurtPerStep = 0 });
        var station = world.Workplaces.Single(w => w.LocationType.Id == world.FireRules!.Brigade!.Station);
        List<Npc> early = [];
        for (int i = 0; i < 12 * 24 * 4 && early.Count == 0; i++)
        {
            clock.Tick(world, Step);
            early = [.. station.Employees.Select(world.FindNpc).OfType<Npc>().Where(n => n.CurrentAction == ActionType.Work && n.CurrentLocation == station.Location && world.Careers!.JobOf(n.Id.Value) is { ArriveMs: 0 })];
        }

        Assert.NotEmpty(early);
        var npc = early[0];
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink());
        var house = world.Buildings.Where(b => b.UnderWork is null && b.Position is not null && world.Workplaces.All(w => w.Building != b.Id)).OrderBy(b => b.Id.Value).First();
        var fire = Fires.IgniteBuilding(world, ctx, "cozinha", house, 900)!;
        long arrives = FireCrew.Send(world, ctx, world.FireRules!, fire, npc, FireCrew.Fight, npc.CurrentLocation, house.Position!.Value, ctx.CurrentMs, 0);
        fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = arrives, Brigade = true });
        for (int i = 0; i < 13 && world.Careers!.JobOf(npc.Id.Value)!.ArriveMs == 0; i++)
        {
            fire.HeatPm = 900;
            clock.Tick(world, Step);
        }

        Assert.True(world.Careers!.JobOf(npc.Id.Value)!.ArriveMs > 0, "o turno começa no fogo");
        Assert.True(FireStation.OnCall(world, npc), "e ele segue lá");
    }

    [Fact]
    public void At_night_the_empty_station_sends_nobody()
    {
        var (v, station, _, house) = Morning();
        while (v.World.CurrentDate.TotalHours % 24 != 2) v.Clock.Tick(v.World);
        Assert.Empty(OnDuty(v.World, station));
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 500)!;
        fire.NoticedMs = v.Ctx.CurrentMs;
        v.Clock.Tick(v.World, Step);
        Assert.DoesNotContain(fire.Crew, h => h.Brigade);
    }

    [Fact]
    public void A_station_that_no_workplace_has_is_refused()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(PeriodPacks.Split(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "bairro-das-horas.json"))).Value.Json)!;
        root["Fire"]!["Brigade"]!["Station"] = 777;
        Assert.Contains("Fire.Brigade.Station", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Theory]
    [InlineData("""{"ArrivesMinutes": 10, "LitresPerMinute": 5, "Station": 0, "Crew": 2}""", "Station")]
    [InlineData("""{"ArrivesMinutes": 10, "LitresPerMinute": 5, "Station": 9}""", "Crew")]
    [InlineData("""{"ArrivesMinutes": 10, "LitresPerMinute": 5, "Station": 9, "Crew": 2, "TurnoutSeconds": 9999}""", "TurnoutSeconds")]
    public void A_wrong_station_is_refused_by_name(string brigade, string field)
    {
        var read = LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadFire("{\"Fire\": {\"Brigade\": " + brigade + "}}");
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }
}
