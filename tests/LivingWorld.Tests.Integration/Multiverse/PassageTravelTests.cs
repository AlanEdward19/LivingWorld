using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1166: a travessia em etapas do pedido à chegada, com o hospedeiro que troca de universo.</summary>
public class PassageTravelTests
{
    private const long DayMs = MultiverseHost.DayMs;
    private const string Player = "viajante", Power = "power.fenda";
    private const int Step = 100;

    private static readonly PassageBreaks Safe = new()
    {
        Injury = new PassageBreak(),
        Held = new PassageBreak { Refund = true },
        Energy = new PassageBreak { Refund = true },
        GiveUp = new PassageBreak { Refund = true, DazeMs = 500 },
    };

    private static MultiverseRules Rules(double follow = 0) => new()
    {
        Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 },
        Passages =
        [
            new PassageRules
            {
                Id = "fenda",
                Prepare = new PassageStage { Ms = 6000, LightM = follow > 0 ? 15 : 0, Breaks = Safe },
                Open = new PassageStage { Ms = 2000, Breaks = Safe },
                Pass = new PassageStage { Ms = 1000, Breaks = new PassageBreaks { Injury = new PassageBreak { Swept = true } } },
                Arrive = new PassageStage { Ms = 3000 },
                Reactions = new PassageReactions { Flee = 0, Stop = 0, Follow = follow },
                Mark = new PassageMark { Ease = 3 },
                Drag = new PassageDrag { RadiusM = 3, MaxUnits = 4 },
            },
        ],
    };

    private static ExtraordinaryScenarioData Powers(string effect) => new(true, [new PowerDescriptor(Power, "test", [effect], "Active", ["carrier.health:5"], "Guaranteed", [], [], [], [])]);

    private static Npc Adult(WorldState world, int index = 0) => world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 45).ElementAt(index);

    private static TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler);

    /// <summary>De pé na rua, com o poder e sem precisar de nada.</summary>
    private static void Ready(WorldState world, Npc npc, CellCoord cell, bool gifted)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetHealth(90);
        foreach (string need in new[] { "hunger", "thirst", "sleep" }) npc.SetBuiltinNeedAtMs(need, 100, now);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, now + 20 * WorldMillis.PerHour);
        if (gifted) world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
    }

    private static void Go(MultiverseHost host, int ms)
    {
        for (int at = 0; at < ms; at += Step)
        {
            host.Host.Clock.Tick(host.World, Step);
            if (host.Service.Following.IsCompleted) continue;
            host.Service.Following.GetAwaiter().GetResult();
            return;
        }
    }

    private static Npc Embodied(MultiverseHost host)
    {
        host.LiveHours(10);
        host.Host.Clock.Tick(host.World, Step);
        var npc = Adult(host.World);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        Ready(host.World, npc, ArrivalSpot.For(host.World, npc).Cell, gifted: true);
        return npc;
    }

    private static int OnTheGround(WorldState world, int resource) => (world.Invention!.LeftLoads ?? []).Where(l => l.ResourceId == resource).Sum(l => l.Quantity);

    [Fact]
    public void Player_prepares_crosses_and_lands_where_the_passage_was_with_what_it_dragged()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var (mother, home) = (host.World, host.Library.CurrentId);
        const int resource = 1;
        var ledger = mother.Invention!;
        long pile = ++ledger.LastLeavingId;
        ledger.PutLeaving(new Leaving(pile, me.CurrentLocation.X, me.CurrentLocation.Y, -1, -1, -1, mother.CurrentDate.TotalHours, 0));
        ledger.Leave(pile, resource, 6);
        int before = OnTheGround(mother, resource);

        var asked = host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Value!;
        Assert.Equal((MultiverseService.Preparing, me.Id.Value), (asked.Outcome, asked.NpcId!.Value));
        Assert.Null(asked.Universe);
        Assert.Same(mother, host.World);
        var view = host.Service.Passages(Player)!;
        Assert.Equal(("prepare", 3 * DayMs), (view.Mine!.Step, view.Mine.ToMs!.Value));
        Assert.Equal(1, view.Mine.Risk!.Success + view.Mine.Risk.Partial + view.Mine.Risk.Failure + view.Mine.Risk.Critical, 6);
        Assert.Equal(["injury", "held", "energy", "giveUp"], view.Mine.Breaks.Select(b => b.Cause));
        Assert.False(host.Service.Jump(2 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok); // uma por vez

        Go(host, 8500);
        Assert.Equal("pass", host.Service.Passages(Player)!.Mine!.Step);
        Assert.Null(host.Service.Passages(Player)!.Mine!.Risk);
        Go(host, 5000);
        Assert.NotEqual(home, host.Library.CurrentId);
        Assert.Equal("A volta", host.View(host.Library.CurrentId).Name);
        var body = PlayerCommands.ControlledBy(host.World, Player)!;
        Assert.Equal(PassageStep.Arrive, host.World.Multiverse!.OngoingOf(body.Id)!.Step);
        Assert.InRange(PlayerGround.PoseOf(host.World, body).X, me.CurrentLocation.X - 6, me.CurrentLocation.X + 6); // o mesmo chão
        Assert.True(mother.FindNpc(me.Id)!.IsAway);
        Assert.Null(mother.Multiverse!.Ongoing);
        // quatro unidades foram; nenhuma se perdeu nem se duplicou
        Assert.Equal(before - 4, OnTheGround(mother, resource));
        Assert.Equal(4, (host.World.Invention!.Leavings ?? []).Where(l => l.X == PlayerGround.PoseOf(host.World, body).X && l.Y == PlayerGround.PoseOf(host.World, body).Y)
            .Sum(l => host.World.Invention.LeftLoads!.Where(x => x.LeavingId == l.Id && x.ResourceId == resource).Sum(x => x.Quantity)));
        Assert.Single(mother.Multiverse.Marks!);
        Assert.Single(host.World.Multiverse.Marks!);

        Go(host, 3500); // a tontura passa
        Assert.Null(host.World.Multiverse!.Ongoing);
    }

    [Fact]
    public void Player_goes_through_to_the_universe_they_chose()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.cross"));
        host.Live(6);
        var first = host.Service.Jump(2 * DayMs, false, "Perto", "admin").Value!.Universe!.Id;
        var second = host.Service.Jump(3 * DayMs, false, "Longe", "admin").Value!.Universe!.Id;
        foreach (var target in new[] { second, first })
        {
            if (host.Library.CurrentId == target) continue;
            if (PlayerCommands.ControlledBy(host.World, Player) is { } there) Ready(host.World, there, PlayerGround.PoseOf(host.World, there), gifted: true);
            else Embodied(host);
            var asked = host.Service.Enter(target, host.Service.VoyagerOf(Player));
            Assert.True(asked.Ok, asked.Error);
            Assert.Equal((MultiverseService.Preparing, false), (asked.Value!.Stage, asked.Value.Entered));
            Go(host, 15_000);
            Assert.Equal(target, host.Library.CurrentId);
            Go(host, 4000);
        }
    }

    [Fact]
    public void Giving_up_returns_the_price_and_the_body_stays()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        Assert.False(host.Service.GiveUp(Player).Ok);
        Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Value!.Outcome);
        Assert.Equal(85, me.Health);
        Go(host, 1000);
        var left = host.Service.GiveUp(Player);
        Assert.True(left.Ok, left.Error);
        Assert.Null(left.Value!.Mine);
        Assert.Equal(90, me.Health);
        Go(host, 12_000);
        Assert.Same(me, PlayerCommands.ControlledBy(host.World, Player));
        Assert.Single(host.Service.Universes());
    }

    /// <summary>Aceite (a) e (c) da #1166 para quem ninguém conduz: vai na hora em que passa, e leva quem quis ir junto; cada um é um só.</summary>
    [Fact]
    public void Two_people_nobody_plays_cross_together_without_waiting_for_midnight()
    {
        using var host = new MultiverseHost(rules: Rules(follow: 5), powers: Powers("multiverse.jump:3"));
        host.Live(6);
        host.LiveHours(10);
        host.Host.Clock.Tick(host.World, Step);
        var (world, home) = (host.World, host.Library.CurrentId);
        var (one, two) = (Adult(world), Adult(world, 1));
        var cell = ArrivalSpot.For(world, one).Cell;
        Ready(world, one, cell, gifted: true);
        Ready(world, two, ArrivalSpot.Near(world, two, new CellCoord(cell.X + 2, cell.Y + 2))!.Value, gifted: false);
        Assert.True(ExtraordinaryInvocationEngine.InvokeAuthored(world, Context(world), one.Id, Power, one.Id).IsSuccess);
        Go(host, 9500);
        Assert.True(one.IsAway && two.IsAway);
        Assert.Equal(home, host.Library.CurrentId);
        Assert.NotEqual(0, world.CurrentDate.Hour);
        var line = host.Service.Universes().Single(u => u.Id != home);
        host.Enter(line.Id);
        host.Live(1); // lá, chega-se na virada do dia, como em toda travessia de quem ninguém conduz
        var there = host.World.Multiverse!.Travelers;
        Assert.Equal([one.Id.Value, two.Id.Value], there.Select(t => t.Home.Value).Order());
        Assert.All(there, t => Assert.True(host.World.FindNpc(t.Body)!.IsAlive));
        Assert.Empty(host.World.Multiverse.Requests);
    }

    /// <summary>Cabe um só: vai quem chegou primeiro ao lado, e não quem tem o menor número.</summary>
    [Fact]
    public void With_room_for_one_the_first_to_arrive_goes_along()
    {
        using var host = new MultiverseHost(rules: Rules(follow: 5), powers: Powers("multiverse.jump:3"));
        host.Live(6);
        host.LiveHours(10);
        host.Host.Clock.Tick(host.World, Step);
        var world = host.World;
        var (one, late, first) = (Adult(world), Adult(world, 1), Adult(world, 2));
        Assert.True(late.Id.Value < first.Id.Value);
        var cell = ArrivalSpot.For(world, one).Cell;
        Ready(world, one, cell, gifted: true);
        Ready(world, late, ArrivalSpot.Near(world, late, new CellCoord(cell.X + 5, cell.Y + 2))!.Value, gifted: false);
        Ready(world, first, ArrivalSpot.Near(world, first, new CellCoord(cell.X + 2, cell.Y + 2))!.Value, gifted: false);
        Assert.True(ExtraordinaryInvocationEngine.InvokeAuthored(world, Context(world), one.Id, Power, one.Id).IsSuccess);
        Go(host, 5000);
        var witnesses = world.Multiverse!.OngoingOf(one.Id)!.Witnesses!;
        long? Beside(Npc npc) => witnesses.Single(w => w.Npc == npc.Id && w.Reaction == PassageReaction.Follow).BesideMs;
        Assert.True(Beside(first) < Beside(late), $"{Beside(first)} {Beside(late)}"); // os dois chegaram
        Go(host, 4500);
        Assert.True(one.IsAway && first.IsAway);
        Assert.False(late.IsAway);
    }

    /// <summary>Levado no meio do preparo por ordem do admin, não parte de novo sozinho quando volta.</summary>
    [Fact]
    public void Being_taken_away_in_the_middle_of_the_preparation_ends_it()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.cross"));
        host.Live(6);
        var (home, mother) = (host.Library.CurrentId, host.World);
        var other = host.Service.Jump(3 * DayMs, false, "Outra", "admin").Value!.Universe!.Id;
        var me = Embodied(host);
        Assert.Equal(MultiverseService.Preparing, host.Service.Enter(other, host.Service.VoyagerOf(Player)).Value!.Stage);
        Go(host, 1000);
        Assert.NotNull(mother.Multiverse!.OngoingOf(me.Id));
        host.Enter(other, host.Service.VoyagerOf(Player)! with { ByOrder = true });
        Assert.Equal(other, host.Library.CurrentId);
        Assert.Null(mother.Multiverse.OngoingOf(me.Id));

        host.Enter(home, host.Service.VoyagerOf(Player)! with { ByOrder = true });
        Assert.Equal(home, host.Library.CurrentId);
        Assert.NotNull(PlayerCommands.ControlledBy(host.World, Player));
        Go(host, 15_000);
        Assert.Equal(home, host.Library.CurrentId);
        Assert.Null(host.World.Multiverse!.Ongoing);
        Assert.Empty(host.World.Multiverse.Requests);
    }

    /// <summary>A rota só conta o que o personagem percebe: ninguém fora da vista, nome só de quem conhece, e a marca só de perto.</summary>
    [Fact]
    public void The_screen_is_told_only_what_the_character_perceives()
    {
        using var host = new MultiverseHost(rules: Rules(follow: 5), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var (world, here) = (host.World, PlayerGround.PoseOf(host.World, me));
        var knows = world.Relationships.Keys.Where(k => k.From == me.Id).Select(k => k.To).ToHashSet();
        var stranger = world.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.AgeYears(world.CurrentDate) > 17 && !knows.Contains(n.Id));
        Ready(world, stranger, ArrivalSpot.Near(world, stranger, new CellCoord(here.X + 4, here.Y + 4))!.Value, gifted: false);
        Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Value!.Outcome);
        Assert.Contains(world.Multiverse!.OngoingOf(me.Id)!.Witnesses!, w => w.Npc == stranger.Id);
        var seen = Assert.Single(host.Service.Passages(Player)!.Mine!.Witnesses, w => w.NpcId == stranger.Id.Value);
        Assert.Equal((null, "approach"), (seen.Name, seen.Doing)); // não se sabe se vem impedir ou ir junto

        stranger.MoveTo(new CellCoord(here.X + 60, here.Y + 60), world.CurrentDate.TotalHours);
        Assert.DoesNotContain(host.Service.Passages(Player)!.Mine!.Witnesses, w => w.NpcId == stranger.Id.Value);

        long until = world.CurrentDate.TotalMilliseconds + DayMs;
        world.TouchMultiverse().Marked(new GroundMark(here, 2, 1, 0, until));
        world.TouchMultiverse().Marked(new GroundMark(new CellCoord(here.X + 60, here.Y + 60), 2, 1, 0, until));
        Assert.Equal((here.X, here.Y), Assert.Single(host.Service.Passages(Player)!.Marks) is var mark ? (mark.X, mark.Y) : default);
    }

    /// <summary>Aceite (b) da #1166 no disco: fechar no meio do preparo, com quem joga dentro, e abrir outro dia continua de onde estava.</summary>
    [Fact]
    public void Closing_in_the_middle_of_the_preparation_and_opening_again_goes_on()
    {
        string directory = Directory.CreateTempSubdirectory("passagem-").FullName;
        try
        {
            NpcId id;
            using (var host = new MultiverseHost(directory, Rules(), powers: Powers("multiverse.jump:3600")))
            {
                host.Live(6, wait: true);
                id = Embodied(host).Id;
                Assert.Equal(MultiverseService.Preparing, host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Value!.Outcome);
                Go(host, 2000);
                host.Library.Save(host.World);
            }
            using (var host = new MultiverseHost(directory, Rules(), powers: Powers("multiverse.jump:3600")))
            {
                host.Gateway.ReleaseBodiesOnOpen();
                Go(host, 10_000); // sem ele no mundo, a passagem espera
                var paused = host.World.Multiverse!.OngoingOf(id)!;
                Assert.Equal((PassageStep.Prepare, 4000L), (paused.Step, paused.PausedMs!.Value));
                Assert.True(host.Gateway.Embody(Player, id, PossessionMode.Common));
                Assert.Equal("prepare", host.Service.Passages(Player)!.Mine!.Step);
                var home = host.Library.CurrentId;
                Go(host, 7500);
                Assert.NotEqual(home, host.Library.CurrentId);
                Assert.NotNull(PlayerCommands.ControlledBy(host.World, Player));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
