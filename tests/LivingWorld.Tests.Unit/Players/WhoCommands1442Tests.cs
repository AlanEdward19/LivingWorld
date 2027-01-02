using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1442: quem manda no corpo. A vida escolhida no Modo carreira espera o jogador; o botão do cuidado vale na hora, nos dois sentidos; e uma ordem vence o que o corpo fazia sozinho.</summary>
public class WhoCommands1442Tests
{
    private const int Fine = 250;

    private static (WorldState World, WorldClock Clock, PlayerService Service, Npc Me) Home(bool chosen)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 268;
        root["StartHour"] = 9;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var me = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, me.Id, "alan", PossessionMode.Full, chosen).IsSuccess);
        return (world, clock, service, me);
    }

    private static void Run(WorldState world, WorldClock clock, double seconds)
    {
        for (int i = 0; i < seconds * 1000 / Fine; i++) clock.Tick(world, Fine);
    }

    private static bool Until(WorldState world, WorldClock clock, double seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * 1000 / Fine && !done(); i++) clock.Tick(world, Fine);
        return done();
    }

    private static void Starve(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, "hunger", -88, now);
        HomeLife.Add(world, npc, "bladder", -92, now);
    }

    private static bool OnItsOwn(Npc npc) => npc.BodyTask is { Auto: true };

    private static void Switch(WorldState world, PlayerService service, Npc npc, bool on, long? id = null) =>
        Assert.True(service.Interact(world, "alan", "will", id ?? npc.Id.Value, on ? "freewill:on" : "freewill:off").IsSuccess);

    [Fact]
    public void The_life_chosen_for_the_campaign_waits_for_the_player_even_with_the_needs_at_the_bottom()
    {
        var (world, clock, _, me) = Home(chosen: true);
        Assert.Equal("alan", me.PlayerCharacterOf);
        Assert.Null(me.Captive);
        Starve(world, me);
        var at = PlayerGround.PoseOf(world, me);
        for (int s = 0; s < 120; s++)
        {
            Run(world, clock, 1);
            Assert.Null(me.BodyTask);
            Assert.Equal(ActionType.Idle, me.CurrentAction);
            Assert.Equal(at, PlayerGround.PoseOf(world, me));
        }
    }

    [Fact]
    public void Taking_the_chosen_life_ends_what_it_was_doing_alone()
    {
        var (world, clock, service, me) = Home(chosen: false);
        Starve(world, me);
        Assert.True(Until(world, clock, 900, () => me.BodyTask is not null), "preparo: sozinha, ela se cuida");
        Assert.True(service.LetLive(world, "alan").IsSuccess);
        if (me.BodyTask is null) me.SetBodyTask(new BodyTask(PlayerGo.Action, world.CurrentDate.TotalMilliseconds, world.CurrentDate.TotalMilliseconds + 60_000));
        Assert.True(service.Incarnate(world, me.Id, "alan", PossessionMode.Full, chosen: true).IsSuccess);
        Assert.Null(me.BodyTask);
        Assert.Null(me.UseQueue);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Turned_off_the_care_stops_at_once_and_turned_on_it_acts(bool chosen)
    {
        var (world, clock, service, me) = Home(chosen);
        Switch(world, service, me, on: false);
        Starve(world, me);
        Run(world, clock, 60);
        Assert.Null(me.BodyTask);
        Switch(world, service, me, on: true, id: me.Id.Value + 1); // o pedido com o id de outra pessoa vale para o corpo conduzido, e é dele que o registro fala
        Assert.Equal(me.Id.Value, service.Log.Last!.TargetId);
        Assert.True(Until(world, clock, 10, () => OnItsOwn(me)), "ligado, ela se levanta sem esperar");
        Switch(world, service, me, on: false);
        Assert.Null(me.BodyTask);
        var at = PlayerGround.PoseOf(world, me);
        Run(world, clock, 120);
        Assert.Null(me.BodyTask);
        Assert.Equal(at, PlayerGround.PoseOf(world, me));
    }

    [Theory]
    [InlineData("walk")]
    [InlineData("jump")]
    public void An_order_beats_the_care_and_the_body_waits_for_the_hands_to_leave(string order)
    {
        var (world, clock, service, me) = Home(chosen: true);
        Starve(world, me);
        Switch(world, service, me, on: true);
        Assert.True(Until(world, clock, 10, () => OnItsOwn(me)));
        var done = order == "walk" ? service.Walk(world, "alan", 0, 1000).Error : service.Jump(world, "alan").Error;
        Assert.Null(done);
        Assert.Null(me.BodyTask);
        if (order == "walk") Assert.True(service.Walk(world, "alan", 0, 0).IsSuccess);
        Run(world, clock, BodyCare.OwnHandsOffMs / 1000 - 2);
        Assert.Null(me.BodyTask);
        Assert.True(Until(world, clock, 10, () => OnItsOwn(me)), "solto, ele volta a se cuidar");
    }

    [Fact]
    public void In_a_world_without_the_catalog_the_care_just_turned_on_does_not_wait_ten_minutes()
    {
        var (arm, npc, service) = PlayerControlTests.Body(1, rules: PlayerRules.Default);
        npc.MarkPlayerCharacter("alan");
        Assert.True(service.SetTickDelta(arm.World, "alan", Fine).IsSuccess);
        Run(arm.World, arm.Clock, 30);
        Assert.Equal(ActionType.Idle, npc.CurrentAction);
        npc.SetThirst(10, arm.World.CurrentDate.TotalHours);
        Switch(arm.World, service, npc, on: true);
        Assert.True(Until(arm.World, arm.Clock, 10, () => npc.CurrentAction is not (null or ActionType.Idle)), "com sede, ele vai beber");
        Switch(arm.World, service, npc, on: false);
        Assert.Equal(ActionType.Idle, npc.CurrentAction);
        Run(arm.World, arm.Clock, 60);
        Assert.Equal(ActionType.Idle, npc.CurrentAction);
    }

    [Fact]
    public void The_choice_and_whose_character_it_is_survive_the_save()
    {
        var (world, _, service, me) = Home(chosen: true);
        Assert.Equal(PlayerService.ChosenLife, service.Log.Last!.Verb);
        Switch(world, service, me, on: true);
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).FindNpc(me.Id)!;
        Assert.Equal(("alan", true), (again.PlayerCharacterOf, again.CareChoice!.Value));
    }
}
