using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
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

    /// <summary>O tempo anda; se se abriu o portal de quem joga (#1453), ele entra: aqui o que se prova é o resto da passagem.</summary>
    private static void Go(MultiverseHost host, int ms)
    {
        for (int at = 0; at < ms; at += Step)
        {
            host.Host.Clock.Tick(host.World, Step);
            if (PlayerCommands.ControlledBy(host.World, Player) is { } opener && host.World.Multiverse!.Portals?.FirstOrDefault(p => p.Owner == opener.Id && !p.Used) is { } portal) host.StepInto(opener, portal);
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

    /// <summary>#1172: a ficha diz o que se sente, e o motivo só a quem o sabe; quem sabe atravessar vê quem à volta não é daqui.</summary>
    [Fact]
    public void Sheet_tells_what_the_distance_from_home_does_and_the_reason_only_when_known()
    {
        using var host = new MultiverseHost(rules: Rules() with { Signature = SignatureRules.Default }, powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var state = host.World.TouchMultiverse();
        PersonSignature Of(Npc npc, double level, bool known) => new(npc.Id, [new SignaturePart(host.World.Seed + 5, 1, 0)], level, 0, 0, known);
        Assert.Null(host.Service.Passages(Player)!.Signature);
        state.Signed(Of(me, 0.1, false));
        Assert.Null(host.Service.Passages(Player)!.Signature); // ainda não se nota
        state.Signed(Of(me, 0.5, false));
        var felt = host.Service.Passages(Player)!.Signature!;
        Assert.Equal((2, null), (felt.Level, felt.Why));
        Assert.NotEmpty(felt.Feeling);
        state.Signed(Of(me, 0.9, true));
        Assert.Equal((3, true), (host.Service.Passages(Player)!.Signature!.Level, host.Service.Passages(Player)!.Signature!.Why is not null));

        Assert.Null(host.Service.Passages(Player)!.Strangers);
        var other = host.World.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Household != me.Household && n.AgeYears(host.World.CurrentDate) > 20);
        other.ExitBuilding();
        other.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, host.World.CurrentDate.TotalHours);
        other.MoveTo(me.CurrentLocation, host.World.CurrentDate.TotalHours);
        state.Signed(Of(other, 0, false));
        Assert.Equal((other.Id.Value, 3), (Assert.Single(host.Service.Passages(Player)!.Strangers!).NpcId, host.Service.Passages(Player)!.Strangers![0].Far));
    }

    [Fact]
    public void Player_prepares_crosses_and_lands_where_the_passage_was_with_what_it_dragged()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var (mother, home) = (host.World, host.Library.CurrentId);

        var asked = host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Value!;
        Assert.Equal((MultiverseService.Preparing, me.Id.Value), (asked.Outcome, asked.NpcId!.Value));
        Assert.Null(asked.Universe);
        Assert.Same(mother, host.World);
        var view = host.Service.Passages(Player)!;
        Assert.Equal(("prepare", 3 * DayMs), (view.Mine!.Step, view.Mine.ToMs!.Value));
        Assert.Equal(1, view.Mine.Risk!.Success + view.Mine.Risk.Partial + view.Mine.Risk.Failure + view.Mine.Risk.Critical, 6);
        Assert.Equal(["injury", "held", "energy", "giveUp"], view.Mine.Breaks.Select(b => b.Cause));
        Assert.True(view.Mine.Paid); // o poder cobrou saúde: há o que devolver
        Assert.False(host.Service.Jump(2 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok); // uma por vez

        Go(host, 8500);
        Assert.Equal("pass", host.Service.Passages(Player)!.Mine!.Step);
        Assert.Null(host.Service.Passages(Player)!.Mine!.Risk);
        // arrasta-se o que está ao pé do portal, que é onde ele passa
        const int resource = 1;
        var ledger = mother.Invention!;
        long pile = ++ledger.LastLeavingId;
        ledger.PutLeaving(new Leaving(pile, me.CurrentLocation.X, me.CurrentLocation.Y, -1, -1, -1, mother.CurrentDate.TotalHours, 0));
        ledger.Leave(pile, resource, 6);
        int before = OnTheGround(mother, resource);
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

    /// <summary>#1187 com #1166: o perigo do corpo para o tempo no meio da passagem. Ela espera onde estava, o tempo solto a leva até o fim, e do outro lado ninguém chega num mundo parado.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Time_held_for_the_body_in_danger_neither_loses_nor_locks_the_passage(bool ordered)
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var home = host.Library.CurrentId;
        Assert.True(host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Ok);
        Go(host, 1000);
        me.SetThirst(3, host.World.CurrentDate.TotalHours);
        host.Simulation.Cycle(host.Players);
        Assert.True(host.Simulation.HeldForCare && host.Simulation.PlayerPaused(host.World));
        Assert.Equal("prepare", host.Service.Passages(Player)!.Mine!.Step);
        if (ordered)
        {
            Assert.True(host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Speed, Speed: 1)).Ok);
            Assert.False(host.Simulation.PlayerPaused(host.World));
            Assert.Equal("prepare", host.Service.Passages(Player)!.Mine!.Step); // soltar o tempo não a interrompe
        }
        Go(host, 15_000);
        Assert.NotEqual(home, host.Library.CurrentId);
        Assert.False(host.Simulation.HeldForCare || host.Simulation.PlayerPaused(host.World));
        host.Simulation.Cycle(host.Players);
        Assert.True(host.Simulation.HeldForCare); // a sede veio junto: o mundo novo avisa por si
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

    /// <summary>#583: o hospedeiro de teste fecha como o <c>Program.cs</c>: a base do registro do jogador, que se escreve ao lado, já está inteira no disco.
    /// Sem essa espera ela ainda se escrevia com a pasta sendo apagada, e o teste caía de vez em quando com "Directory not empty".</summary>
    [Fact]
    public void Closing_the_host_waits_for_the_player_log_to_reach_the_disk()
    {
        string directory = Directory.CreateTempSubdirectory("passagem-").FullName;
        try
        {
            var host = new MultiverseHost(directory, Rules(), population: 1000); // com mil pessoas a base leva muito mais para se escrever do que o banco para fechar
            host.Gateway.Log.BeforeCommand("mundo", host.World);
            host.Dispose();
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            Assert.NotNull(PlayerLogStore.Read(directory, "mundo"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>#1167: quem cai em outro tempo não sabe que dia é até alguém dali contar, ou até viver um dia no lugar; e do que sabe das linhas, só entram
    /// a em que está, a de onde é e as de que se lembra.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_falls_in_another_time_finds_out_the_date_there(bool talks)
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var home = host.Library.CurrentId;
        var stranger = host.Service.Jump(2 * DayMs, false, "Que ele nunca viu", "admin").Value!.Universe!.Id;
        Embodied(host);
        Assert.True(host.Service.Passages(Player)!.DateKnown);
        Assert.Equal([home], host.Service.KnownLines(Player)!.Select(l => l.Id));
        Assert.True(host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        var view = host.Service.Passages(Player)!;
        Assert.Equal((false, false, host.Library.CurrentId), (view.DateKnown, view.Leaving, view.UniverseId));
        var known = host.Service.KnownLines(Player)!;
        Assert.Equal([(host.Library.CurrentId, false), (home, true)], known.Select(l => (l.Id, l.IsHome)));
        Assert.DoesNotContain(known, l => l.Id == stranger);

        var world = host.World;
        var body = PlayerCommands.ControlledBy(world, Player)!;
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(LostInTime.Is(reopened, body.Id));
        if (talks) LostInTime.Talked(world, body, world.Npcs.First(n => n.IsAlive && n.Id != body.Id));
        else
        {
            for (int h = 0; h < 26; h++)
            {
                foreach (string need in new[] { "hunger", "thirst", "sleep" }) body.SetBuiltinNeedAtMs(need, 100, world.CurrentDate.TotalMilliseconds);
                if (h < 23) Assert.True(LostInTime.Is(world, body.Id));
                host.LiveHours(1);
            }
        }
        Assert.True(host.Service.Passages(Player)!.DateKnown);
        Assert.Contains(host.Service.KnownLines(Player)![0].Memories, m => m.Text.Contains(talks ? "conversando com" : "vivendo no lugar", StringComparison.Ordinal));
    }

    /// <summary>#1167: com dois poderes que voltam no tempo, vale o alcance do que ele usou, e não o do melhor.</summary>
    [Fact]
    public void The_chosen_power_decides_how_far_it_reaches()
    {
        var powers = new ExtraordinaryScenarioData(true, [
            new PowerDescriptor(Power, "test", ["multiverse.jump:3600"], "Active", [], "Guaranteed", [], [], [], []),
            new PowerDescriptor("power.curto", "test", ["multiverse.jump:1"], "Active", [], "Guaranteed", [], [], [], [])]);
        using var host = new MultiverseHost(rules: Rules(), powers: powers);
        host.Live(6);
        var me = Embodied(host);
        host.World.UpsertExtraordinaryCarrier(host.World.CarrierOf(me.Id)! with { PowerIds = [Power, "power.curto"] });
        Assert.Equal(DayMs, host.Service.Preview(3 * DayMs, null, Player, "power.curto").Value!.Passage!.ReachMs);
        Assert.NotNull(host.Service.Preview(3 * DayMs, null, Player, "power.curto").Value!.Passage!.Refusal);
        Assert.Equal(3600 * DayMs, host.Service.Preview(3 * DayMs, null, Player).Value!.Passage!.ReachMs);
        var voyager = host.Service.VoyagerOf(Player)!;
        Assert.Equal(409, host.Service.Jump(3 * DayMs, true, null, Player, voyager with { PowerId = "power.curto" }).Status);
        Assert.Null(host.World.Multiverse!.Ongoing);
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, voyager with { PowerId = Power }).Ok);
        Assert.Equal(Power, host.World.Multiverse.OngoingOf(me.Id)!.Source);
    }

    /// <summary>#1167: o objeto que atravessa aparece no que o corpo pode fazer; escolher por ali não vende a casa nem atravessa, e quem tem também um poder diz
    /// com qual dos dois vai.</summary>
    [Fact]
    public void Object_in_the_hands_is_offered_as_a_means_and_can_be_chosen_over_the_power()
    {
        const int key = 7;
        using var host = new MultiverseHost(rules: Rules() with { Artifacts = [new TravelArtifact(key)] }, powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        Assert.DoesNotContain(PlayerInteractions.Offers(host.World, me), o => o.Kind == PlayerInteractions.CrossingKind);
        me.TakeCarried();
        Assert.True(me.PickUp(new ResourceType(key), 1, 10).IsSuccess);
        var offer = Assert.Single(PlayerInteractions.Offers(host.World, me), o => o.Kind == PlayerInteractions.CrossingKind);
        Assert.Equal((key, "jump"), ((int)offer.Id, offer.Verbs[0]));
        string hash = WorldSnapshot.CanonicalHash(host.World);
        Assert.False(PlayerInteractions.Interact(host.World, Context(host.World), me, offer.Kind, offer.Id, "jump").IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(host.World));

        Assert.Equal("power", host.Service.Preview(3 * DayMs, null, Player).Value!.Passage!.Means);
        Assert.Equal("object", host.Service.Preview(3 * DayMs, null, Player, CrossingMeans.ObjectId(key)).Value!.Passage!.Means);
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { PowerId = CrossingMeans.ObjectId(key) }).Ok);
        Assert.Equal(CrossingMeans.ObjectId(key), host.World.Multiverse!.OngoingOf(me.Id)!.Source);
        Assert.False(host.Service.Passages(Player)!.Mine!.Paid); // o objeto fica nas mãos: soltar não tem o que devolver
        Assert.True(host.World.SlowRequested); // e o tempo volta a 1×: a 300× as etapas passariam num piscar
    }

    /// <summary>#1167: a régua de quem joga conta só o que o personagem dele pode saber: os fatos de quem ele conhece e os que não são de ninguém.</summary>
    [Fact]
    public void The_history_a_player_reads_is_only_of_who_the_character_knows()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var world = host.World;
        var met = world.Relationships.Keys.Where(k => k.From == me.Id).Select(k => k.To.Value).Append(me.Id.Value).ToHashSet();
        var stranger = world.Npcs.First(n => !met.Contains(n.Id.Value));
        foreach (var (id, who) in new[] { (910_001L, stranger.Id), (910_002L, me.Id) })
            world.AddFact(new Fact(new FactId(id), world.CurrentDate.TotalHours, WorldEventKind.Starvation, [who], null, 0.95, $"{who.Value}|de fome"));
        var all = host.Service.Timeline(null, 200)!;
        Assert.Contains(all.Facts, f => f.Id == 910_001);
        var mine = host.Service.Timeline(null, 200, Player)!;
        Assert.Contains(mine.Facts, f => f.Id == 910_002);
        Assert.DoesNotContain(mine.Facts, f => f.Id == 910_001);
        Assert.Equal(all.Instants, mine.Instants);
        Assert.All(mine.Facts, f => Assert.True(f.Participants.Count == 0 || f.Participants.Any(p => p == me.Id.Value || met.Contains(p))));
    }

    /// <summary>#1167: quem não sabe que dia é e sai do jogo antes de viver o dia não o perde: ele recomeça na volta. Quem morre ou parte deixa a conta daqui.</summary>
    [Fact]
    public void The_day_that_tells_the_date_waits_for_who_is_away()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        Embodied(host);
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        var world = host.World;
        var id = PlayerCommands.ControlledBy(world, Player)!.Id;
        PlayerAway.Leave(world, Context(world), world.FindNpc(id)!);
        host.LiveHours(30);
        Assert.True(LostInTime.Is(world, id));
        PlayerAway.Return(world, Context(world), world.FindNpc(id)!);
        host.LiveHours(25);
        Assert.False(LostInTime.Is(world, id));

        foreach (bool dies in new[] { true, false })
        {
            var other = Adult(world, dies ? 1 : 2);
            world.TouchMultiverse().LostTrack(other.Id);
            LostInTime.LiveADay(world, Context(world), other);
            if (dies)
            {
                other.Die(world.CurrentDate);
                host.LiveHours(25);
                Assert.False(LostInTime.Is(world, other.Id));
                continue;
            }
            var capsule = Crossing.Leave(world, Context(world), other, 77);
            Assert.False(LostInTime.Is(world, other.Id));
            Assert.True(capsule.Undated); // e leva a dúvida consigo: chegar perto da mesma data não conta que dia é
            Crossing.Undo(world, Context(world), Assert.Single(world.Multiverse!.Absent, a => a.Home == other.Id));
            Assert.True(LostInTime.Is(world, other.Id));
        }
    }

    /// <summary>#1167: a conversa que o jogador puxa com qualquer pessoa também conta que dia é.</summary>
    [Fact]
    public void Talking_to_someone_tells_the_date()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var world = host.World;
        var other = world.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.AgeYears(world.CurrentDate) > 17 && !world.Relationships.ContainsKey(new RelationshipKey(n.Id, me.Id)));
        Ready(world, other, me.CurrentLocation, gifted: false);
        world.TouchMultiverse().LostTrack(me.Id);
        Assert.False(host.Service.Passages(Player)!.DateKnown);
        var said = PlayerInteractions.Interact(world, Context(world), me, "person", other.Id.Value, "talk");
        Assert.True(said.IsSuccess, said.Error);
        Assert.True(host.Service.Passages(Player)!.DateKnown);
    }

    /// <summary>#1167: a passagem só anda com o tempo correndo. Parado por quem joga, começar o solta; parado por quem administra, não começa.</summary>
    [Fact]
    public void A_stopped_clock_never_holds_a_passage()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        host.Simulation.Pause();
        var refused = host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player));
        Assert.Equal((409, true), (refused.Status, refused.Error.Contains("parado", StringComparison.Ordinal)));
        Assert.Equal((null, 90), (host.World.Multiverse!.Ongoing, me.Health)); // nem começou nem cobrou
        host.Simulation.Resume();
        Assert.Equal(200, host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Speed, Speed: 0)).Status);
        Assert.True(host.Simulation.PlayerPaused(host.World));
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        Assert.False(host.Simulation.PlayerPaused(host.World));
    }

    /// <summary>#1167: a prévia soma o que o preparo cobra ao preço do poder: o que ela libera, o motor começa.</summary>
    [Fact]
    public void The_preview_refuses_what_the_preparation_cannot_charge()
    {
        var rules = Rules();
        var passage = rules.Passages![0];
        rules = rules with { Passages = [passage with { Prepare = passage.Prepare with { Costs = ["carrier.health:10"] } }] };
        using var host = new MultiverseHost(rules: rules, powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        foreach (int health in new[] { 12, 90 })
        {
            me.SetHealth(health);
            bool allowed = host.Service.Preview(3 * DayMs, null, Player).Value!.Passage!.Refusal is null;
            Assert.Equal(health == 90, allowed);
            Assert.Equal(allowed, host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        }
    }

    /// <summary>#1158 + #1167: a prévia diz o risco da travessia inteira, e quem leu um risco menor do que o de agora não parte.</summary>
    [Fact]
    public void The_preview_tells_the_risk_of_every_stage_and_a_risk_that_rose_refuses()
    {
        var rules = Rules();
        var passage = rules.Passages![0];
        rules = rules with { Passages = [passage with { Prepare = passage.Prepare with { Costs = ["energy.spend:5"] }, Open = passage.Open with { Costs = ["energy.spend:200"] } }] };
        var power = Powers("multiverse.jump:3600").Descriptors[0] with { Costs = ["energy.spend:10"], Energy = new PowerEnergyDescriptor(100, []), Toll = new PowerTollDescriptor(0, 0, 0, 1, 0, []) };
        using var host = new MultiverseHost(rules: rules, powers: new(true, [power]));
        host.Live(6);
        var me = Embodied(host);
        me.SetHealth(90);
        var shown = host.Service.Preview(3 * DayMs, null, Player).Value!.Passage!;
        Assert.Equal(["energy.spend:215"], shown.Costs);
        Assert.Equal((115, 100.0, true), (shown.Price!.Health, shown.Price.DeathPercent, shown.Price.Dangerous));
        var voyager = host.Service.VoyagerOf(Player)!;
        Assert.Contains("o risco de morrer subiu para 100%", host.Service.Jump(3 * DayMs, true, null, Player, voyager with { SeenDeathPercent = 0 }).Error, StringComparison.Ordinal);
        Assert.Null(host.World.Multiverse!.Ongoing);
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, voyager with { SeenDeathPercent = 100 }).Ok);
    }

    /// <summary>#1167: morrer no meio do preparo acaba com a passagem, e quem jogava já não conduz ninguém.</summary>
    /// <summary>#691 com #1191: quem é levado embora no ar e morre da queda morre aqui: o universo aberto continua sendo este, e ninguém fica a caminho.</summary>
    [Fact]
    public void Being_taken_away_during_a_deadly_fall_kills_here_and_nobody_travels()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var (world, home) = (host.World, host.Library.CurrentId);
        world.UsePlayers(world.Players with { Impact = new BodyImpactRules { FaintMps = 200 } });
        Impacts.Push(world, Context(world), me, 1, 0, Impacts.MassKg(world, me) * 14, Impacts.Blow, Adult(world, 1), defended: false);
        Assert.True(me.Combat!.Thrown is { Landed: false, Harm: > 0 });
        me.SetHealth(me.Combat.Thrown!.Harm);
        var gone = host.Service.Jump(3 * DayMs, true, "A volta", "admin", new Voyager(me.Id, Player, ByOrder: true));
        Assert.Equal((false, 409), (gone.Ok, gone.Status));
        Assert.Equal($"npcId: {me.Name} morreu da queda antes de partir. A passagem se fechou.", gone.Error); // o motivo, não um erro genérico
        Assert.Equal([home], host.Service.Universes().Select(u => u.Id)); // a linha aberta para ele não fica guardada sem ninguém
        Assert.Single(host.Library.List());
        Assert.Equal((home, true), (host.Library.CurrentId, ReferenceEquals(world, host.World)));
        Assert.True(me is { IsAway: false, DeathDate: not null });
        Assert.DoesNotContain(world.Multiverse!.Absent, a => a.Home == me.Id);
        Assert.Null(PlayerCommands.ControlledBy(world, Player));
        host.LiveHours(2); // o mundo segue
    }

    [Fact]
    public void Dying_during_the_preparation_ends_the_passage()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var home = host.Library.CurrentId;
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        Go(host, 2000);
        me.Die(host.World.CurrentDate);
        Go(host, 12_000);
        Assert.Equal((home, null, 0), (host.Library.CurrentId, host.World.Multiverse!.Ongoing, host.World.Multiverse.Requests.Count));
        Assert.Null(host.Service.Passages(Player)); // a rota responde 404: o corpo se perdeu
    }

    /// <summary>#1167: de uma linha, quem joga lê só o que o personagem conhece: nem linha, nem ramo, nem viagem de desconhecido.</summary>
    [Fact]
    public void The_line_a_player_reads_hides_the_lines_and_the_trips_it_does_not_know()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var home = host.Library.CurrentId;
        var hidden = host.Service.Jump(2 * DayMs, false, "Que ele nunca viu", "admin").Value!.Universe!.Id;
        var me = Embodied(host);
        Assert.Contains(host.Service.Timeline(home, 200)!.Branches, b => b.UniverseId == hidden);
        Assert.Null(host.Service.Timeline(hidden, 200, Player));
        var mine = host.Service.Timeline(home, 200, Player)!;
        Assert.Empty(mine.Branches);
        Assert.DoesNotContain(mine.Events, e => e.Universes.Contains(hidden));

        string name = me.Name;
        Assert.True(host.Service.Jump(3 * DayMs, true, "A volta", Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        var (there, body) = (host.Library.CurrentId, PlayerCommands.ControlledBy(host.World, Player)!);
        mine = host.Service.Timeline(home, 200, Player)!; // a de casa ele conhece, e o que há nela é dos mesmos de lá
        Assert.Equal([there], mine.Branches.Select(b => b.UniverseId));
        Assert.Contains(mine.Events, e => e.Kind == "crossed" && e.Payload == name);
        Assert.Equal(home, host.Service.Timeline(there, 200, Player)!.ParentId);
        var met = host.World.Relationships.Keys.Where(k => k.From == body.Id).Select(k => k.To.Value).Append(body.Id.Value).ToHashSet();
        Assert.All(mine.Facts, f => Assert.True(f.Participants.Count == 0 || f.Participants.Any(met.Contains)));
    }

    /// <summary>#1167 com a #827: a fome de uma cidade não cita ninguém. Quem joga só a lê se a cidade do personagem a conta, na linha aberta e na que ele deixou.</summary>
    [Fact]
    public void A_player_reads_of_a_town_only_what_the_town_of_the_character_tells()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        var me = Embodied(host);
        var home = host.Library.CurrentId;
        var (untold, told, nobodys, own) = Happen(me, 920_000);
        Assert.Equal([untold, told, nobodys, own], Read(null));
        Assert.Equal([told, nobodys, own], Read(Player));

        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        Assert.NotEqual((home, me.Id), (host.Library.CurrentId, PlayerCommands.ControlledBy(host.World, Player)!.Id));
        Assert.Equal([untold, told, nobodys, own], Read(null));
        Assert.Equal([told, nobodys, own], Read(Player)); // lá o corpo dele tinha outro número

        var visited = host.Library.CurrentId;
        var abroad = PlayerCommands.ControlledBy(host.World, Player)!;
        (untold, told, nobodys, own) = Happen(abroad, 940_000);
        host.World.AddNpcMemory(abroad.Id, MemoryCategory.Episodic, "o que viu lá", 90, host.World.CurrentDate.TotalHours, [], abroad.CurrentLocation, 50); // é por lembrar que ele conhece a linha
        host.Enter(home, host.Service.VoyagerOf(Player)! with { ByOrder = true });
        Assert.Equal((home, me.Id), (host.Library.CurrentId, PlayerCommands.ControlledBy(host.World, Player)!.Id));
        home = visited; // agora é a visitada que ficou para trás
        Assert.Equal([untold, told, nobodys, own], Read(null));
        Assert.Equal([told, nobodys, own], Read(Player));

        FactId[] Read(string? player) => [.. host.Service.Timeline(home, 500, player)!.Facts.Where(f => f.Id > untold.Value - 1 && f.Id < untold.Value + 4).Select(f => new FactId(f.Id)).OrderBy(f => f.Value)];

        (FactId Untold, FactId Told, FactId Nobodys, FactId Own) Happen(Npc self, long from)
        {
            var world = host.World;
            var town = world.FindCity(self.City)!;
            var all = (Of(world, from + 1, null, town.Id), Told: Of(world, from + 2, null, town.Id), Of(world, from + 3, null, null), Of(world, from + 4, self.Id, town.Id));
            long now = world.CurrentDate.TotalHours;
            town.SetCanonSlots([.. town.CanonSlots, new ReportState(world.NextReportIdAndAdvance(), all.Told, town.Id, TransmissionMediumType.OralTradition, 0, 0.9, now, now)]);
            return all;
        }

        static FactId Of(WorldState world, long id, NpcId? who, CityId? city)
        {
            long now = world.CurrentDate.TotalHours;
            world.AddFact(new Fact(new FactId(id), now, WorldEventKind.Starvation, who is { } one ? [one] : [], city, 0.95, who is { } hungry ? $"{hungry.Value}|de fome" : $"famine|{city?.Value}|9|{now}|{now}"));
            return new FactId(id);
        }
    }

    /// <summary>#1167: o diário relê a linha de onde a pessoa veio sem abrir o bloco outra vez, e quando essa linha vive mais a leitura é a nova.</summary>
    [Fact]
    public void The_line_he_left_is_opened_once_and_read_again_when_it_lives_on()
    {
        using var host = new MultiverseHost(rules: Rules(), powers: Powers("multiverse.jump:3600"));
        host.Live(6);
        Embodied(host);
        var home = host.Library.CurrentId;
        Assert.True(host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)).Ok);
        host.Through(Player);
        var (first, cost) = Read();
        var (again, less) = Read();
        Assert.Equal(first.Facts.Select(f => f.Id), again.Facts.Select(f => f.Id));
        Assert.True(less * 4 < cost, $"a segunda leitura alocou {less}, a primeira {cost}");

        var dormant = host.Library.LoadDormant(home);
        var met = host.World.Relationships.Keys.Where(k => k.From == PlayerCommands.ControlledBy(host.World, Player)!.Id).Select(k => k.To).ToHashSet();
        var left = dormant.Npcs.Where(n => n.IsAlive).ToLookup(n => met.Contains(n.Id) && host.World.FindNpc(n.Id)?.Name == n.Name);
        foreach (var who in new[] { left[true].First(), left[false].First() })
            dormant.AddFact(new Fact(dormant.NextFactIdAndAdvance(), dormant.CurrentDate.TotalHours, WorldEventKind.Birth, [who.Id], who.City, 1, "na mesma hora da outra gravação"));
        host.Library.SaveDormant(home, dormant, new LivingWorld.Infrastructure.EventLog.BufferingWorldEventSink());
        Assert.Equal([left[true].First().Id.Value], Assert.Single(Read().View.Facts.ExceptBy(first.Facts.Select(f => f.Id), f => f.Id)).Participants);

        (TimelineView View, long Cost) Read()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var view = host.Service.Timeline(home, 200, Player)!;
            return (view, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }
}
