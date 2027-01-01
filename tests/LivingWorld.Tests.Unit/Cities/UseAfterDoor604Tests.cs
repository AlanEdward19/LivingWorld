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
    [InlineData(Fine, 1000)]
    [InlineData(Fine, 1033)] // o passo real dura milissegundos quebrados: acaba no meio de um tick
    [InlineData(3_600_000, 1000)] // no Δ de uma hora o passo cabe no tick: a chegada é na hora, não no tick seguinte
    public void An_npc_follows_the_same_rule_and_arrives_when_the_step_ends(int deltaMs, int stepMs)
    {
        var (world, clock, service, marina, home, piece, use) = House(throughDoor: false);
        Assert.True(service.SetTickDelta(world, "alan", deltaMs).IsSuccess);
        long began = world.CurrentDate.TotalMilliseconds, ready = began + stepMs;
        marina.Step(ready, 0, began);

        var begun = ObjectUsage.Begin(world, Ctx(world), marina, home, piece, use);

        Assert.True(begun.IsSuccess, begun.Error);
        for (int i = 0; i < 10 && marina.BodyTask is { Doing: false }; i++) clock.Tick(world, deltaMs);
        Assert.True(marina.BodyTask is { Doing: true });
        if (deltaMs == Fine) Assert.InRange(marina.BodyTask!.StartedAtMs, ready, ready + Fine - 1); // no primeiro tick depois do passo, sem andada fina
        else Assert.Equal(began, marina.BodyTask!.StartedAtMs);
    }

    /// <summary>#830: quem ninguém conduz, no meio de um passo curto, também começa a conversa, que espera o passo acabar.</summary>
    [Fact]
    public void An_npc_mid_step_starts_the_talk_when_the_step_ends()
    {
        var (world, clock, _, marina, _, _, _) = House(throughDoor: false);
        var other = world.Npcs.Single(n => n.IsAlive && n.Id != marina.Id && n.Household == marina.Household);
        long now = world.CurrentDate.TotalMilliseconds, ready = now + 1000;
        foreach (var n in new[] { marina, other }) { n.SetBodyTask(null); n.SetCurrentActionAtMs(Domain.Behavior.ActionType.Idle, now); n.Step(now, 0, now); }
        marina.Step(ready, 0, now);

        var talk = SocialInteractions.Start(world, Ctx(world), marina, other, "chat");

        Assert.True(talk.IsSuccess, talk.Error); // antes: ocupada até o passo acabar
        Assert.True(talk.Value!.Accepted, talk.Value.Note);
        Assert.False(marina.BodyTask!.Doing);
        for (int i = 0; i < 8 && marina.BodyTask is { Doing: false }; i++) clock.Tick(world, Fine);
        Assert.True(marina.BodyTask is { Doing: true, Use: "chat" });
        Assert.InRange(marina.BodyTask!.StartedAtMs, ready, ready + Fine);
    }

    /// <summary>#830: a ida até um móvel cede ao corte, como a do "ir até"; o uso já começado não.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_the_way_to_a_piece_the_tree_is_still_offered(bool doing)
    {
        var (arm, npc, service, _) = InTheWoods(3);
        long now = arm.World.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(new BodyTask(ObjectUsage.Action, now, now + 600_000) { Use = "relax", Building = -1, Doing = doing, LastMs = now });

        var tree = PlayerService.Reach(arm.World, "alan")!.SingleOrDefault(o => o.Kind == "nature");

        Assert.Equal(doing, tree is null);
        if (tree is null) return;
        var cut = service.Interact(arm.World, "alan", "nature", tree.Id, "gather");
        Assert.True(cut.IsSuccess, cut.Error);
        Assert.NotEqual(ObjectUsage.Action, npc.BodyTask!.Action);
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
        var (arm, npc, service, at) = InTheWoods(3);
        PlayerNature.Take(arm.World, at, arm.World.CurrentDate.TotalMilliseconds, PlayerNature.Capacity(arm.World, at) - 1); // sobra uma: o corpo aguenta sem beber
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

    /// <summary>O campo novo (<c>BodyTask.Waits</c>) fica fora do JSON quando falso: o mundo gravado antes dele abre com o mesmo estado canônico, e o
    /// gravado no meio da espera volta esperando.</summary>
    [Fact]
    public void A_world_saved_before_or_during_the_wait_reloads_to_the_same_canonical_json()
    {
        var (world, _, _, marina, home, piece, use) = House(throughDoor: false);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.DoesNotContain("\"Waits\"", WorldSnapshot.Serialize(world));
        marina.Step(now + 1033, 0, now);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), marina, home, piece, use).IsSuccess);
        string waiting = WorldSnapshot.Serialize(world);
        Assert.Contains("\"Waits\":true", waiting);

        foreach (string saved in new[] { waiting, waiting.Replace(",\"Waits\":true", "") })
            Assert.Equal(saved, WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved)));
    }

    [Theory]
    [InlineData(SocialInteractions.Action)]
    [InlineData(Fainting.FaintAction)]
    public void A_short_task_in_course_is_not_replaced_by_a_cut(string action)
    {
        var (arm, npc, service, _) = InTheWoods(3);
        var tree = Assert.Single(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        long now = arm.World.CurrentDate.TotalMilliseconds;
        var task = new BodyTask(action, now, now + 60_000) { Use = "chat", Partner = npc.Id.Value + 1, Doing = true, LastMs = now };
        npc.SetBodyTask(task);
        npc.Step(task.UntilMs, 0, now);
        if (action == Fainting.FaintAction) Ctx(arm.World).ScheduleEventAtMs(task.UntilMs, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|fw");

        Assert.DoesNotContain(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        Assert.False(service.Interact(arm.World, "alan", "nature", tree.Id, "gather").IsSuccess);
        Assert.Equal(task, npc.BodyTask); // antes: o corte entrava no lugar da conversa, e o desmaiado levantava sem voltar a si
        if (action != Fainting.FaintAction) return;
        arm.Clock.Tick(arm.World, 60_000);
        Assert.False(Fainting.Down(npc), "volta a si na hora marcada");
    }

    [Theory]
    [InlineData(PlayerGo.Action, false)]
    [InlineData(ObjectUsage.Action, true)]
    public void Going_somewhere_or_an_idle_pastime_yields_to_the_cut(string action, bool auto)
    {
        var (arm, npc, service, _) = InTheWoods(3);
        long now = arm.World.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(new BodyTask(action, now, now + 60_000) { Use = "relax", Auto = auto, LastMs = now });

        var tree = Assert.Single(PlayerService.Reach(arm.World, "alan")!, o => o.Kind == "nature");
        var cut = service.Interact(arm.World, "alan", "nature", tree.Id, "gather");

        Assert.True(cut.IsSuccess, cut.Error);
        Assert.Equal(PlayerTasks.Gather, npc.BodyTask!.Action);
    }

    [Fact]
    public void Talking_right_after_the_door_is_accepted_and_starts_when_the_step_ends()
    {
        var (world, clock, _, marina, _, _, _) = House(throughDoor: true);
        var other = world.Npcs.Single(n => n.Id != marina.Id);
        other.MoveTo(PlayerGround.PoseOf(world, marina), 0);
        long now = world.CurrentDate.TotalMilliseconds, ready = marina.StepReadyAtMs;
        other.Step(now, 0, now);
        other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);

        var talk = SocialInteractions.Start(world, Ctx(world), marina, other, "chat");

        Assert.True(talk.IsSuccess, talk.Error); // antes: "conflict: social: você está no meio de outra coisa"
        Assert.True(talk.Value!.Accepted, talk.Value.Note);
        Assert.True(marina.BodyTask is { Action: SocialInteractions.Action, Doing: false }, "a conversa espera o passo acabar");
        for (int i = 0; i < 200 && marina.BodyTask is { Doing: false }; i++) clock.Tick(world, Fine);
        Assert.True(marina.BodyTask is { Action: SocialInteractions.Action, Doing: true }, "a conversa acontece");
        Assert.True(marina.BodyTask!.StartedAtMs >= ready, "só depois de o passo acabar");
    }
}
