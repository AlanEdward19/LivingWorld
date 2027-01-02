using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1442: o personagem do jogador com o cuidado ligado atende cada necessidade urgente, seja qual for o jeito dele. No impulsivo e instável o "à toa" valia mais que o sono, a fome e a sede
/// urgentes, e ele ficava parado (o corpo 400 do save do mundo livre: 77,5 contra 77).</summary>
public class CareOverLeisure1442Tests
{
    private const int Fine = 250;

    private sealed record Scene(WorldState World, WorldClock Clock, PlayerService Service, Npc Me);

    /// <summary>Mundo sem catálogo de necessidades, em casa, com quem mais gosta de ficar à toa.</summary>
    private static Scene Idler(bool own = true)
    {
        var (world, _) = ScenarioRunner.Create(1442, initialPopulation: 150);
        world.UsePlayers(PlayerRules.Default);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents());
        clock.Run(world, 72);
        var me = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } && n.AgeYears(world.CurrentDate) >= 14)
            .OrderByDescending(n => PersonalityWeighting.WeightOf(n.Personality, ActionType.Idle)).ThenBy(n => n.Id.Value).First();
        Assert.True(50 * PersonalityWeighting.WeightOf(me.Personality, ActionType.Idle) + world.NeedsRules.ContinuityBonus > 72, $"o à toa dele não vale mais que a necessidade em 28: {me.Personality}");
        var home = world.FindHousehold(me.Household!.Value)!;
        me.MoveTo(home.Location, world.CurrentDate.TotalHours);
        foreach (int id in new[] { world.EconomyRules.FoodResourceId, world.EconomyRules.WaterResourceId }) home.Deposit(new ResourceType(id), 20);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        if (own) me.MarkPlayerCharacter("alan");
        Assert.True(service.Incarnate(world, me.Id, "alan").IsSuccess);
        foreach (string id in new[] { "hunger", "thirst", "sleep" }) Put(world, me, id, 90);
        return new Scene(world, clock, service, me);
    }

    private static void Put(WorldState world, Npc npc, string id, int level)
    {
        long hour = world.CurrentDate.TotalHours;
        if (id == "hunger") npc.SetHunger(level, hour); else if (id == "thirst") npc.SetThirst(level, hour); else npc.SetSleep(level, hour);
    }

    private static int Level(WorldState world, Npc npc, string id)
    {
        long hour = world.CurrentDate.TotalHours;
        return id == "hunger" ? npc.HungerAt(hour) : id == "thirst" ? npc.ThirstAt(hour) : npc.SleepAt(hour);
    }

    private static void Switch(Scene s, bool on) =>
        Assert.True(s.Service.Interact(s.World, "alan", "will", s.Me.Id.Value, on ? "freewill:on" : "freewill:off").IsSuccess);

    private static bool Until(Scene s, double seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * 1000 / Fine && !done(); i++) s.Clock.Tick(s.World, Fine);
        return done();
    }

    [Theory]
    [InlineData("hunger", ActionType.Eat)]
    [InlineData("thirst", ActionType.Eat)]
    [InlineData("sleep", ActionType.Sleep)]
    public void An_idler_with_the_care_on_answers_the_urgent_need_and_it_rises(string need, ActionType answer)
    {
        var s = Idler();
        Put(s.World, s.Me, need, 28);
        Assert.False(Until(s, 30, () => s.Me.CurrentAction is not (null or ActionType.Idle)), "desligado, ele espera o jogador");

        Switch(s, on: true);
        Assert.True(Until(s, 5, () => s.Me.CurrentAction == answer), $"ligado, com {need} em 28: {s.Me.CurrentAction}");
        Assert.True(Until(s, 9 * 3600, () => Level(s.World, s.Me, need) >= 50), $"{need} não subiu: {Level(s.World, s.Me, need)}");
    }

    [Fact]
    public void The_care_lets_go_of_the_bed_at_once_when_turned_off()
    {
        var s = Idler();
        Put(s.World, s.Me, "sleep", 28);
        Switch(s, on: true);
        Assert.True(Until(s, 5, () => s.Me.CurrentAction == ActionType.Sleep));
        Switch(s, on: false);
        Assert.False(Until(s, 60, () => s.Me.CurrentAction != ActionType.Idle), "desligado, ele se levanta e espera");
    }

    [Fact]
    public void Without_a_home_to_sleep_in_he_sleeps_where_he_can_and_still_rests()
    {
        var s = Idler();
        s.World.FindHousehold(s.Me.Household!.Value)!.Evict(s.World.CurrentDate.TotalHours);
        Put(s.World, s.Me, "sleep", 28);
        Switch(s, on: true);
        Assert.True(Until(s, 3600, () => s.Me.CurrentAction == ActionType.Sleep), $"{s.Me.CurrentAction}");
        Assert.True(Until(s, 12 * 3600, () => Level(s.World, s.Me, "sleep") >= 40), $"sono {Level(s.World, s.Me, "sleep")}");
    }

    /// <summary>Onde há catálogo (a campanha), cada necessidade que o cuidado promete começa um uso por conta dele.</summary>
    [Theory]
    [InlineData("hunger")]
    [InlineData("thirst")]
    [InlineData("sleep")]
    [InlineData("bladder")]
    [InlineData("hygiene")]
    public void With_the_catalog_each_need_of_the_care_starts_its_use(string need)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 268;
        root["StartHour"] = 9;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var me = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, me.Id, "alan", PossessionMode.Full, chosen: true).IsSuccess);
        var s = new Scene(world, clock, service, me);
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (string id in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene" }) HomeLife.Add(world, me, id, 100, now);
        HomeLife.Add(world, me, need, -92, now);
        double low = HomeLife.Value(world, me, need, now)!.Value;
        Assert.False(Until(s, 30, () => me.BodyTask is not null || me.CurrentAction != ActionType.Idle));

        Switch(s, on: true);
        Assert.True(Until(s, 3 * 3600, () => HomeLife.Value(world, me, need, world.CurrentDate.TotalMilliseconds) >= low + 20),
            $"{need} ficou em {HomeLife.Value(world, me, need, world.CurrentDate.TotalMilliseconds):0} ({me.CurrentAction}, {me.BodyTask})");
    }
}
