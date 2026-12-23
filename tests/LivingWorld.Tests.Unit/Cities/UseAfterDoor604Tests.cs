using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerNatureTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#604: usar um móvel e cortar lenha logo depois de um passo curto (a porta) segue a regra do andar e do "ir até" (#599): só a tarefa longa
/// recusa; o passo em curso acaba e o uso começa em seguida. Uma regra para o jogador, para a fila e para o NPC.</summary>
public class UseAfterDoor604Tests
{
    private const int Fine = 250;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private sealed record Setup(WorldState World, WorldClock Clock, PlayerService Service, Npc Marina, long Home, int Piece, string Use);

    /// <summary>Marina na casa; com <paramref name="throughDoor"/>, conduzida e no meio do passo de entrar pela porta.</summary>
    private static Setup House(bool throughDoor)
    {
        var root = SandboxFixtures.CoupleOnly(SandboxFixtures.Parse());
        root["Seed"] = 267;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var home = world.Buildings.Single();
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int sofa = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "sofa");
        if (throughDoor)
        {
            Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
            var door = PlayerGround.DoorOf(home)!.Value;
            marina.MoveTo(door.Doorstep, 0);
            Assert.True(service.Move(world, "alan", door.Door.X - door.Doorstep.X, door.Door.Y - door.Doorstep.Y).IsSuccess);
            Assert.True(marina.StepReadyAtMs > world.CurrentDate.TotalMilliseconds, "o passo da porta ainda corre");
        }

        return new Setup(world, clock, service, marina, home.Id.Value, sofa, "relax");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Using_furniture_right_after_the_door_is_accepted_and_happens(bool queued)
    {
        var (world, clock, service, marina, home, piece, use) = House(throughDoor: true);
        long ready = marina.StepReadyAtMs;

        string? refused = queued ? ObjectUsage.Enqueue(world, Ctx(world), marina, home, piece, use).Error
            : service.Interact(world, "alan", "object", home * 1000 + piece, $"use:{use}").Error;

        Assert.Null(refused); // antes: "conflict: use: o corpo está ocupado"
        Assert.True(marina.UseQueue is not { Count: > 0 }, "o corpo está livre: a ação começa, não espera na fila");
        Assert.Equal((use, false), (marina.BodyTask!.Use, marina.BodyTask.Doing));
        for (int i = 0; i < 2000 && marina.BodyTask is { Doing: false }; i++) clock.Tick(world, Fine);
        Assert.True(marina.BodyTask is { Doing: true }, "o uso acontece");
        Assert.True(marina.BodyTask!.StartedAtMs >= ready, "só depois de o passo acabar");
        Assert.Equal(use, marina.BodyTask.Use);
    }

    [Theory]
    [InlineData(Fine)]
    [InlineData(3_600_000)] // no Δ de uma hora o passo cabe no tick: a chegada é na hora, não no tick seguinte
    public void An_npc_follows_the_same_rule_and_arrives_when_the_step_ends(int deltaMs)
    {
        var (world, clock, service, marina, home, piece, use) = House(throughDoor: false);
        Assert.True(service.SetTickDelta(world, "alan", deltaMs).IsSuccess);
        long ready = world.CurrentDate.TotalMilliseconds + 1000;
        marina.Step(ready, 0, world.CurrentDate.TotalMilliseconds);

        var begun = ObjectUsage.Begin(world, Ctx(world), marina, home, piece, use);

        Assert.True(begun.IsSuccess, begun.Error);
        for (int i = 0; i < 10 && marina.BodyTask is { Doing: false }; i++) clock.Tick(world, deltaMs);
        Assert.True(marina.BodyTask is { Doing: true });
        Assert.Equal(deltaMs == Fine ? ready : ready - 1000, marina.BodyTask!.StartedAtMs);
    }

    [Fact]
    public void A_long_task_still_refuses_the_use_and_the_gather()
    {
        var (world, clock, service, marina, home, piece, use) = House(throughDoor: true);
        long now = world.CurrentDate.TotalMilliseconds;
        marina.Step(now + PlayerInteractions.LongTaskMs + 60_000, 0, now);
        var refused = service.Interact(world, "alan", "object", home * 1000 + piece, $"use:{use}");
        Assert.False(refused.IsSuccess);
        Assert.Contains("ocupado", refused.Error);
        Assert.Null(marina.BodyTask);

        var (arm, npc, woods, _) = InTheWoods(3);
        now = arm.World.CurrentDate.TotalMilliseconds;
        npc.Step(now + PlayerInteractions.LongTaskMs + 60_000, 0, now);
        Assert.DoesNotContain(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
    }

    [Fact]
    public void Cutting_wood_right_after_a_short_step_is_offered_and_starts_when_the_step_ends()
    {
        var (arm, npc, service, _) = InTheWoods(3);
        long now = arm.World.CurrentDate.TotalMilliseconds, ready = now + 1000;
        npc.Step(ready, 0, now);

        var tree = Assert.Single(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        var cut = service.Interact(arm.World, "alan", "nature", tree.Id, "gather");

        Assert.True(cut.IsSuccess, cut.Error); // antes: "conflict: gather: o corpo ainda está ocupado"
        Assert.Equal(ready, npc.BodyTask!.StartedAtMs);
        Assert.Equal(ready + npc.BodyTask.Units * npc.BodyTask.PerUnitMs, npc.StepReadyAtMs);
        while (npc.CarriedQuantity < 1 && npc.BodyTask is not null) arm.Clock.Tick(arm.World, 600_000);
        Assert.Equal(1, npc.CarriedQuantity);
    }

    [Fact]
    public void The_last_minutes_of_a_cut_do_not_accept_another_cut_on_top()
    {
        var (arm, npc, service, _) = InTheWoods(3);
        var tree = Assert.Single(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        Assert.True(service.Interact(arm.World, "alan", "nature", tree.Id, "gather", 1).IsSuccess);
        var first = npc.BodyTask!;
        long Left() => first.UntilMs - arm.World.CurrentDate.TotalMilliseconds;
        while (Left() > 60_000) arm.Clock.Tick(arm.World, Left() > 600_000 ? 600_000 : 60_000); // falta 1 min

        Assert.DoesNotContain(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        Assert.False(service.Interact(arm.World, "alan", "nature", tree.Id, "gather", 1).IsSuccess);
        Assert.Equal(first.StartedAtMs, npc.BodyTask!.StartedAtMs);
        arm.Clock.Tick(arm.World, 60_000);
        Assert.Equal(first.Units, npc.CarriedQuantity); // a última unidade saiu na hora marcada
    }
}
