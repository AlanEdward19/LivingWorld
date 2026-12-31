using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>#691 com a #1166: a fenda entre dois universos e a passagem em etapas no mesmo mundo. Pela fenda se passa a pé; a passagem se prepara, cobra e pode perder o destino.</summary>
public class RiftAndPassageTests
{
    private const long DayMs = MultiverseHost.DayMs;
    private const string Player = "viajante", Power = "power.fenda";
    private const int Price = 5;

    private static readonly PassageBreaks Safe = new()
    {
        Injury = new PassageBreak(),
        Held = new PassageBreak { Refund = true },
        Energy = new PassageBreak { Refund = true },
        GiveUp = new PassageBreak { Refund = true, DazeMs = 500 },
    };

    private static MultiverseRules Rules => IncursionHostTests.With(IncursionHostTests.Short) with
    {
        Passages =
        [
            new PassageRules
            {
                Id = "fenda",
                Prepare = new PassageStage { Ms = 6000, Breaks = Safe },
                Open = new PassageStage { Ms = 2000, Breaks = Safe },
                Pass = new PassageStage { Ms = 1000, Breaks = new PassageBreaks() },
                Arrive = new PassageStage { Ms = 1000 },
                Reactions = new PassageReactions { Flee = 0, Stop = 0, Follow = 0 },
            },
        ],
    };

    private static MultiverseHost Host() => new(rules: Rules,
        powers: new(true, [new PowerDescriptor(Power, "test", ["multiverse.cross"], "Active", [$"carrier.health:{Price}"], "Guaranteed", [], [], [], [])]));

    private static Guid Line(MultiverseHost host, string name, long atMs = 2 * DayMs) => host.Service.Jump(atMs, enter: false, name, "admin").Value!.Universe!.Id;

    private static ulong SeedOf(MultiverseHost host, Guid id) => host.Service.Registry()!.Find(id)!.Seed;

    private static Npc[] Adults(WorldState world) => [.. world.Npcs.Where(n => n is { IsAlive: true, ControllerId: null } && n.AgeYears(world.CurrentDate) is > 20 and < 45)];

    private static void Ready(WorldState world, Npc npc, CellCoord cell, bool gifted = false)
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

    private static Npc Embodied(MultiverseHost host)
    {
        host.Host.Clock.Tick(host.World, 100);
        var npc = Adults(host.World)[0];
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        Ready(host.World, npc, ArrivalSpot.For(host.World, npc).Cell, gifted: true);
        return npc;
    }

    /// <summary>O universo acaba: o que resta dele é a ficha.</summary>
    /// <summary>Anda <paramref name="ms"/> em passos que dividem a hora, os únicos que o relógio aceita.</summary>
    private static void Advance(MultiverseHost host, int ms)
    {
        while (ms > 0)
        {
            int step = ms;
            while (!WorldMillis.IsValidTickDelta(step)) step--;
            host.Host.Clock.Tick(host.World, step);
            ms -= step;
        }
    }

    private static void Finish(MultiverseHost host, Guid id) => host.Service.Registry()!.End(id, new UniverseEnd(0, "x", "x", 0, 0, 0, 0, 0));

    /// <summary>Em cima da fenda atravessa na hora, de graça, mesmo com um poder que leva tempo; fora dela, o poder se prepara e cobra.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_the_rift_one_walks_through_and_beside_it_the_passage_is_prepared(bool on)
    {
        using var host = Host();
        host.Live(4);
        var (home, other) = (host.Library.CurrentId, Line(host, "Irmã"));
        host.Enter(other);
        host.Enter(home);
        Assert.True(host.Service.StartIncursion(new StartIncursionRequest(other)).Ok);
        for (int day = 0; day < 12 && Radius() == 0; day++) host.LiveWaiting(1);
        int radius = Radius();
        Assert.True(radius > 0);
        host.LiveWaiting(0, hours: 10);

        var me = Embodied(host);
        var spot = Rift().Spot;
        Ready(host.World, me, on ? spot : new CellCoord(spot.X + radius + 3, spot.Y), gifted: true);
        var mother = host.World;
        var asked = host.Service.Enter(other, host.Service.VoyagerOf(Player));
        Assert.True(asked.Ok, asked.Error);
        host.Wait();
        if (on)
        {
            Assert.Equal(other, host.Library.CurrentId);
            Assert.Null(mother.Multiverse!.Ongoing);
            Assert.Null(host.World.Multiverse!.Ongoing);
            Assert.Equal(90, PlayerCommands.ControlledBy(host.World, Player)!.Health);
            return;
        }
        Assert.Equal(MultiverseService.Preparing, asked.Value!.Stage);
        Assert.Equal(home, host.Library.CurrentId);
        Assert.Equal(PassageStep.Prepare, mother.Multiverse!.OngoingOf(me.Id)!.Step);
        Assert.Equal(90 - Price, me.Health);

        WorldIncursion Rift() => host.World.Multiverse!.Incursions!.Single(i => !i.Over);
        int Radius() => host.World.Multiverse!.Incursions?.FirstOrDefault(i => !i.Over)?.RadiusAt(host.World.CurrentDate.TotalMilliseconds, DayMs) ?? 0;
    }

    /// <summary>Preso ou de cama em cima da fenda: não passa a pé, e lê por quê. Com um poder, valem as regras do poder; por ordem de quem administra, passa.</summary>
    [Fact]
    public void Who_cannot_walk_does_not_step_through_the_rift()
    {
        using var host = Host();
        host.Live(4);
        var (home, other) = (host.Library.CurrentId, Line(host, "Irmã"));
        host.Enter(other);
        host.Enter(home);
        Assert.True(host.Service.StartIncursion(new StartIncursionRequest(other)).Ok);
        for (int day = 0; day < 12 && Radius() == 0; day++) host.LiveWaiting(1);
        host.LiveWaiting(0, hours: 10);
        var me = Embodied(host);
        var world = host.World;
        world.RemoveExtraordinaryCarrier(me.Id);
        Ready(world, me, world.Multiverse!.Incursions!.Single(i => !i.Over).Spot);

        var custody = new LivingWorld.Simulation.Crime.Custody { Npc = me.Id.Value, X = me.CurrentLocation.X, Y = me.CurrentLocation.Y, UntilTick = world.CurrentDate.TotalHours + 240 };
        (world.Crime!.Court ??= new()).Custody.Add(custody);
        Refused();
        Ready(world, me, me.CurrentLocation, gifted: true);
        host.Service.Enter(other, host.Service.VoyagerOf(Player)); // o poder decide: abre, cobra ou recusa, mas não passa na hora
        host.Wait();
        Assert.Equal(home, host.Library.CurrentId);
        Assert.False(me.IsAway);
        LivingWorld.Simulation.Multiverse.Passages.Drop(world, me.Id);
        world.RemoveExtraordinaryCarrier(me.Id);
        world.Crime.Court.Custody.Remove(custody);

        var ill = new LivingWorld.Domain.Health.Infection(me.Id, 0, world.CurrentDate.TotalHours + 240) { Symptomatic = true, Bedridden = true };
        world.AddInfection(ill);
        Refused();
        Assert.True(host.Service.Enter(other, new Voyager(me.Id, ByOrder: true)).Ok);
        host.Wait();
        Assert.Equal(other, host.Library.CurrentId);

        void Refused()
        {
            var asked = host.Service.Enter(other, host.Service.VoyagerOf(Player));
            Assert.Equal((false, 409, MultiverseService.HeldAtRiftError), (asked.Ok, asked.Status, asked.Error));
            Assert.Equal(home, host.Library.CurrentId);
        }

        int Radius() => host.World.Multiverse!.Incursions?.FirstOrDefault(i => !i.Over)?.RadiusAt(host.World.CurrentDate.TotalMilliseconds, DayMs) ?? 0;
    }

    /// <summary>Dois pedidos com o mesmo destino: o da fenda leva quem ninguém conduz, sem cobrar; quem joga ela não leva, e a passagem dele parte com o preço dela.</summary>
    [Fact]
    public void Rift_takes_who_nobody_plays_for_free_and_never_the_player()
    {
        using var host = Host();
        host.Live(4);
        var other = Line(host, "Irmã");
        host.LiveHours(23);
        var me = Embodied(host);
        var world = host.World;
        var (drifter, seed) = (Adults(world)[0], SeedOf(host, other));
        (int health, long coin) = (drifter.Health, drifter.Wallet.Amount);
        var jailed = Adults(world).First(n => n != drifter && n != me); // preso entre o pedido e a virada: a fenda não o tira da cela
        var custody = new LivingWorld.Simulation.Crime.Custody { Npc = jailed.Id.Value, X = jailed.CurrentLocation.X, Y = jailed.CurrentLocation.Y, UntilTick = world.CurrentDate.TotalHours + 240 };
        (world.Crime!.Court ??= new()).Custody.Add(custody);
        foreach (var id in new[] { me.Id, drifter.Id, jailed.Id }) world.TouchMultiverse().Request(new CrossingRequest(id, world.CurrentDate.TotalMilliseconds, "fenda", RiftTo: seed));
        host.LiveHours(1);
        host.WaitCollision();

        Assert.Same(world, host.World);
        Assert.Empty(world.Multiverse!.Requests);
        Assert.True(me.IsAlive && !me.IsAway);
        Assert.True(drifter.IsAway);
        Assert.False(jailed.IsAway);
        Assert.Same(custody, world.Crime!.Court!.CustodyOf(jailed.Id.Value));
        Assert.Null(world.Crime.Court.OutlawOf(jailed.Id.Value));
        var gone = Assert.Single(host.Service.Registry()!.Crossings, c => c.To == other);
        Assert.Equal((drifter.Id, health, coin), (gone.Waiting!.FromBody, (int)gone.Waiting.Body[nameof(Npc.Health)]!, gone.Waiting.Coin));

        Ready(world, me, ArrivalSpot.For(world, me).Cell, gifted: true);
        Assert.Equal(MultiverseService.Preparing, host.Service.Enter(other, host.Service.VoyagerOf(Player)).Value!.Stage);
        host.Through(Player);
        Assert.Equal(other, host.Library.CurrentId);
        Assert.Equal(90 - Price, PlayerCommands.ControlledBy(host.World, Player)!.Health);
    }

    /// <summary>Quem abriu e quem foi junto partem com uma gravação só, quem abriu primeiro; se ela falha, os dois estão onde estavam, com o que tinham.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_together_leave_in_one_save_or_not_at_all(bool fails)
    {
        using var host = Host();
        host.Live(4);
        var other = Line(host, "Irmã");
        host.LiveHours(10);
        host.Host.Clock.Tick(host.World, 100);
        var world = host.World;
        var pair = Adults(world).Take(2).Reverse().ToArray(); // quem abre não é o de menor número
        var cell = ArrivalSpot.For(world, pair[0]).Cell;
        Ready(world, pair[0], cell, gifted: true);
        Ready(world, pair[1], ArrivalSpot.Near(world, pair[1], cell)!.Value);
        world.TouchMultiverse().Request(new CrossingRequest(pair[0].Id, world.CurrentDate.TotalMilliseconds, Power, Rolled: new CrossingAttempt(ResolutionResult.Success, null, 0),
            ToSeed: SeedOf(host, other), Passage: "fenda", With: [pair[1].Id]));
        var before = pair.Select(n => (n.CurrentLocation, n.Wallet.Amount)).ToArray();
        (int alive, long supply) = (world.AliveNpcIndex.Alive.Count, WorldEnding.Coin(world));

        int saves = 0;
        var saved = host.Library.Saved!;
        host.Library.Saved = (id, at) =>
        {
            saves++;
            if (fails) throw new IOException("disco cheio");
            saved(id, at);
        };
        if (fails) Assert.Throws<IOException>(() => host.Host.Clock.Tick(world, 100));
        else host.Host.Clock.Tick(world, 100);

        Assert.Equal(1, saves);
        Assert.Empty(world.Multiverse!.Requests);
        var gone = host.Service.Registry()!.Crossings.Where(c => c.To == other).ToArray();
        if (!fails)
        {
            Assert.Equal(pair.Select(n => n.Id), gone.Select(c => c.Person));
            Assert.Equal(alive - 2, world.AliveNpcIndex.Alive.Count);
            return;
        }
        Assert.Empty(gone);
        Assert.Null(world.Multiverse.Absent.FirstOrDefault(a => a.InTransit is not null));
        pair = [.. pair.Select(n => world.FindNpc(n.Id)!)]; // quem volta a si volta num corpo refeito
        Assert.All(pair, n => Assert.True(n.IsAlive && !n.IsAway));
        Assert.Equal(before, pair.Select(n => (n.CurrentLocation, n.Wallet.Amount)));
        Assert.Equal((alive, supply), (world.AliveNpcIndex.Alive.Count, WorldEnding.Coin(world)));
    }

    [Fact]
    public void No_route_leads_to_a_universe_that_ended()
    {
        using var host = Host();
        host.Live(4);
        var (home, gone) = (host.Library.CurrentId, Line(host, "Acabado"));
        var me = Embodied(host);
        ulong seed = SeedOf(host, gone);
        Finish(host, gone);

        var enter = host.Service.Enter(gone, host.Service.VoyagerOf(Player)); // antes de preparar e de cobrar
        Assert.Equal((409, true), (enter.Status, enter.Error!.Contains("acabou", StringComparison.Ordinal)));
        Assert.Null(host.World.Multiverse!.Ongoing);
        Assert.Equal(90, me.Health);
        Assert.Equal(409, host.Service.Enter(gone).Status);

        foreach (ulong? to in new ulong?[] { seed, null }) // o destino escolhido, e o mais próximo quando só resta o que acabou
        {
            var npc = Adults(host.World)[to is null ? 0 : 1];
            host.World.TouchMultiverse().Request(new CrossingRequest(npc.Id, host.World.CurrentDate.TotalMilliseconds, Power, Rolled: new CrossingAttempt(ResolutionResult.Success, null, 0), ToSeed: to));
            host.Host.Clock.Tick(host.World, 100);
            Assert.True(npc.IsAlive && !npc.IsAway);
            string why = CrossingRoll.Tell(to is null ? CrossingRefusal.Nowhere : CrossingRefusal.Gone); // também onde nunca houve colisão
            Assert.EndsWith(why, Assert.Single(PlayerDiary.Of(host.World, npc, Player, null, null), e => e.Kind == nameof(WorldEventKind.CrossingWentWrong)).Text, StringComparison.Ordinal);
            Assert.Contains(host.Service.Timeline(home, 50)!.Events, e => e.Kind == "crossing.refused" && e.Payload == $"{npc.Name}: {why}");
        }
        Assert.Empty(host.World.Multiverse!.Requests);
        Assert.Empty(host.Service.Registry()!.Crossings);

        Finish(host, home);
        var jump = host.Service.Jump(2 * DayMs, enter: false, null, "admin");
        Assert.Equal((409, true), (jump.Status, jump.Error!.Contains("acabou", StringComparison.Ordinal)));
    }

    /// <summary>O destino acaba depois de a passagem começar: ela se desfaz na virada do dia ou, se já era tarde para isso, na hora de passar. O preço volta e a pessoa fica.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Destination_that_ends_while_the_passage_opens_gives_the_price_back(bool midnight)
    {
        using var host = Host();
        host.Live(4);
        var (home, gone) = (host.Library.CurrentId, Line(host, "Acabado"));
        host.LiveHours(midnight ? 23 : 10);
        if (midnight) Advance(host, WorldMillis.PerHour - 3000);
        var me = Embodied(host);
        Assert.Equal(MultiverseService.Preparing, host.Service.Enter(gone, host.Service.VoyagerOf(Player)).Value!.Stage);
        Assert.Equal(90 - Price, me.Health);
        Finish(host, gone);
        var body = host.World.NeedsRules.Physiology;
        int slept = midnight && body.Enabled ? Math.Max(1, (int)Math.Round(body.RecoveryPerDayByAge.At(me.AgeYears(host.World.CurrentDate)))) : 0; // a virada do dia também sara
        if (midnight)
        {
            for (int at = 0; at < 3000; at += 100) host.Host.Clock.Tick(host.World, 100);
            Assert.True(host.World.Multiverse!.EndOf(me.Id) is { Refund: true, Step: PassageStep.Prepare });
        }
        else host.Through(Player);
        Assert.Null(host.World.Multiverse!.Ongoing);
        Assert.Empty(host.World.Multiverse.Requests);
        Assert.Equal(home, host.Library.CurrentId);
        Assert.Same(me, PlayerCommands.ControlledBy(host.World, Player));
        Assert.Equal(90 + slept, me.Health);
        Assert.Contains(PlayerDiary.Of(host.World, me, Player, null, null), e => e.Text?.EndsWith(CrossingRoll.Tell(CrossingRefusal.Gone), StringComparison.Ordinal) == true);
        Assert.Single(host.Service.Timeline(home, 50, Player)!.Events, e => e.Kind == "crossing.refused");
    }

    /// <summary>Num universo parado, a passagem para quem acabou se desfaz na virada e isso se grava já: se o que vem depois se perde e o dia é revivido, a história não a conta duas vezes.</summary>
    [Fact]
    public void Passage_undone_in_a_parked_universe_is_told_once_even_if_the_next_days_are_lived_again()
    {
        string directory = Directory.CreateTempSubdirectory("lw-desfeita-").FullName;
        var host = new MultiverseHost(directory, Rules);
        try
        {
            host.Live(4, wait: true);
            var (home, line, gone) = (host.Library.CurrentId, Line(host, "Irmã"), Line(host, "Acabado", 3 * DayMs));
            host.Enter(line);
            host.LiveHours(23, wait: true);
            var world = host.World;
            var opener = Adults(world)[0];
            Ready(world, opener, opener.CurrentLocation);
            long now = world.CurrentDate.TotalMilliseconds;
            world.TouchMultiverse().Put(new OngoingCrossing(opener.Id, 1, "fenda", "teste", PassageStep.Prepare, now, now + 2 * WorldMillis.PerHour, opener.CurrentLocation, opener.Health, ToSeed: SeedOf(host, gone)));
            host.Library.Save(world);
            host.Enter(home);
            Finish(host, gone);
            host.LiveHours(4 * MultiverseHost.Day, wait: true);

            host.Refuse(directory, line, after: (now + WorldMillis.PerHour) / WorldMillis.PerHour);
            Assert.True(host.Service.Enter(line).Ok);
            host.Wait();
            Assert.True(host.Service.CurrentJob is { Failed: true }, "o banco não recusou");
            Assert.Equal(1, Told());
            host.Accept(directory);
            host.Enter(line);
            Assert.Null(host.World.Multiverse!.Ongoing);
            Assert.Equal(1, Told());

            int Told() => host.Service.Registry()!.Journal.Count(e => e.Kind == "crossing.refused");
        }
        finally
        {
            host.Dispose();
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>#691 com a #1167: quem joga lê por que a passagem dele não o levou, na linha aberta e, depois, na que deixou; o que houve com um desconhecido, não.</summary>
    [Fact]
    public void The_player_reads_why_the_passage_led_nowhere_here_and_after_leaving_and_not_of_a_stranger()
    {
        using var host = Host();
        host.Live(4);
        var (home, other, gone) = (host.Library.CurrentId, Line(host, "Irmã"), Line(host, "Acabado", 3 * DayMs));
        host.LiveHours(10);
        var me = Embodied(host);
        Assert.Equal(MultiverseService.Preparing, host.Service.Enter(gone, host.Service.VoyagerOf(Player)).Value!.Stage);
        ulong seed = SeedOf(host, gone);
        Finish(host, gone);
        host.Through(Player);
        Assert.Same(me, PlayerCommands.ControlledBy(host.World, Player));
        var stranger = host.World.Npcs.FirstOrDefault(n => n.IsAlive && n.Id != me.Id && n.AgeYears(host.World.CurrentDate) > 20 && !host.World.Relationships.Keys.Any(k => k.From == me.Id && k.To == n.Id)
            && host.World.Npcs.Count(o => o.Name == n.Name) == 1);
        if (stranger is not null) Ask(host.World, stranger.Id, seed);
        host.Host.Clock.Tick(host.World, 100);
        string why = CrossingRoll.Tell(CrossingRefusal.Gone);

        Assert.Contains(PlayerDiary.Of(host.World, me, Player, null, null), e => e.Text?.EndsWith(why, StringComparison.Ordinal) == true);
        Reads();
        host.Enter(other, host.Service.VoyagerOf(Player)! with { ByOrder = true });
        Assert.Equal(other, host.Library.CurrentId);
        Reads();

        void Reads()
        {
            Assert.Equal([$"{me.Name}: {why}"], Refusals(Player));
            Assert.Equal(stranger is null ? 1 : 2, Refusals(null).Length);
        }
        string[] Refusals(string? player) => [.. host.Service.Timeline(home, 50, player)!.Events.Where(e => e.Kind == "crossing.refused").Select(e => e.Payload)];
    }

    /// <summary>De um homônimo quem joga não lê nada: o evento diz quem é a pessoa. Do que foi gravado antes disso só resta o nome, e vale ele.</summary>
    [Theory]
    [InlineData("crossed")]
    [InlineData("crossing.refused")]
    public void The_player_does_not_read_of_a_namesake(string kind)
    {
        using var host = Host();
        host.Live(4);
        var (home, other) = (host.Library.CurrentId, Line(host, "Irmã"));
        var me = Embodied(host);
        ulong seed = host.World.Seed;
        var registry = host.Service.Registry()!;
        string said = kind == "crossed" ? me.Name : $"{me.Name}: porque sim";
        long born = me.BirthDate.TotalMilliseconds;
        long Told(EventPerson? who) => registry.Append(kind, [home], said, [0], who: who).Id;
        var (own, twin, namesake, abroad) = (Told(new(seed, me.Id, born)), Told(new(SeedOf(host, other), me.Id, born)), Told(new(seed, new NpcId(999_999), born)), Told(new(SeedOf(host, other), me.Id, born + 1)));
        long old = Told(null);

        var read = host.Service.Timeline(home, 50, Player)!.Events.Select(e => e.Id).ToHashSet();
        Assert.Superset(new HashSet<long> { own, twin }, read); // ele, e ele mesmo na linha irmã
        Assert.DoesNotContain(namesake, read);
        Assert.DoesNotContain(abroad, read);
        Assert.Equal(kind == "crossed", read.Contains(old));
        Assert.Superset(new HashSet<long> { own, twin, namesake, abroad, old }, host.Service.Timeline(home, 50)!.Events.Select(e => e.Id).ToHashSet());
    }

    private static void Ask(WorldState world, NpcId who, ulong? toSeed = null, long? toMs = null, NpcId[]? with = null, string[]? costs = null) =>
        world.TouchMultiverse().Request(new CrossingRequest(who, world.CurrentDate.TotalMilliseconds, Power, toMs, costs, new CrossingAttempt(ResolutionResult.Success, toMs, 0), toSeed, Passage: "fenda", With: with));

    /// <summary>Num dia de colisão o registro é também da fatia ao lado. Quem ninguém conduz e passa no meio do dia sai daqui no mesmo instante, com o corpo que tinha; o registro só o conhece na
    /// virada. Com a fatia pronta antes, presa até o fim do dia, ou o mundo fechado e reaberto no meio, a história é a mesma; e o registro os conhece na ordem em que passaram, ainda que dois
    /// deles vão, em horas diferentes, para o mesmo lugar.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Passing_in_the_middle_of_a_collision_day_leaves_at_once_and_tells_the_same_story()
    {
        static string Tell(bool stuck, bool reopen)
        {
            string directory = Directory.CreateTempSubdirectory("lw-passagem-").FullName;
            var rules = Rules with { CatchUpMaxDays = 4 };
            var host = new MultiverseHost(directory, rules, population: 24);
            var order = new List<NpcId>();
            try
            {
                host.Live(4);
                var line = Line(host, "Devedora");
                host.Live(20); // ela deve vinte dias: há fatia todo dia
                Assert.True(host.Service.StartIncursion(new StartIncursionRequest(line)).Ok);
                host.LiveWaiting(1, hours: MultiverseHost.Day - 1);
                while (host.Library.Waits!()) Thread.Sleep(1);
                if (stuck)
                    lock (host.Library.Gate) Half();
                else Half();
                while (host.Library.Waits!()) Thread.Sleep(1);
                host.Host.Clock.Tick(host.World);
                host.Library.Save(host.World);
                Assert.Equal(order, host.Service.Registry()!.Crossings.Select(c => c.Person));
                Assert.DoesNotContain(host.World.Multiverse!.Absent, a => a.Bound is not null || a.InTransit is not null);
                host.LiveWaiting(1);
                host.Library.Closing!();
                var registry = host.Service.Registry()!;
                return string.Join('\n', registry.Journal.Select(e => $"{e.Kind} {e.Payload} {string.Join(',', e.Universes)}")
                    .Concat(registry.Crossings.Select(c => $"{c.Id} {c.To} {c.ArrivesAtMs} {c.Waiting is null}")).Append(WorldSnapshot.CanonicalHash(host.World)));
            }
            finally { host.Dispose(); Directory.Delete(directory, true); }

            void Half()
            {
                host.Host.Clock.Tick(host.World); // a virada chama a fatia
                host.Library.Save(host.World);
                if (!stuck) host.Library.Settling!();
                for (int hour = 0; hour < 10; hour++) host.Host.Clock.Tick(host.World);
                host.Host.Clock.Tick(host.World, 100);
                var world = host.World;
                var people = Adults(world).Take(6).ToArray();
                Assert.Equal(6, people.Length);
                ulong owing = host.Service.Registry()!.Universes.Single(u => u.Name == "Devedora").Seed;
                foreach (var npc in people) Ready(world, npc, ArrivalSpot.For(world, npc).Cell);
                int alive = world.AliveNpcIndex.Alive.Count;
                Ask(world, people[2].Id, toSeed: owing, with: [people[1].Id]);
                Ask(world, people[3].Id, toMs: 3 * DayMs);
                Ask(world, people[4].Id); // para onde for mais perto
                Ask(world, people[5].Id, toSeed: owing);
                order.AddRange(new[] { 2, 1, 3, 4, 5, 0 }.Select(i => people[i].Id));
                host.Host.Clock.Tick(world, 100);
                Assert.All(people[1..], n => Assert.True(n.IsAway));
                Assert.Equal(alive - 5, world.AliveNpcIndex.Alive.Count);
                Assert.Empty(world.Multiverse!.Requests);
                Assert.Empty(host.Service.Registry()!.Crossings);
                Assert.Equal(order[..5], world.Multiverse.Absent.Where(a => a.Bound is not null).Select(a => a.Home));
                Assert.All(world.Multiverse.Absent.Where(a => a.Bound is not null), a => Assert.Equal(90, (int)a.InTransit!.Body[nameof(Npc.Health)]!)); // ninguém paga de novo
                if (reopen)
                {
                    host.Library.Save(world);
                    host.Dispose();
                    host = new MultiverseHost(directory, rules);
                    Assert.Equal(5, host.World.Multiverse!.Absent.Count(a => a.Bound is not null));
                }
                Advance(host, WorldMillis.PerHour - 200);
                host.Host.Clock.Tick(host.World);
                host.Host.Clock.Tick(host.World, 100);
                var last = host.World.FindNpc(order[^1])!; // o de menor número passa por último, para onde outros três já foram
                Ready(host.World, last, ArrivalSpot.For(host.World, last).Cell);
                Ask(host.World, last.Id, toSeed: owing);
                host.Host.Clock.Tick(host.World, 100);
                Assert.True(last.IsAway);
                Advance(host, WorldMillis.PerHour - 200);
                while (host.World.CurrentDate.Hour != MultiverseHost.Day - 1) host.Host.Clock.Tick(host.World);
            }
        }
        string story = Tell(stuck: false, reopen: false);
        Assert.Equal(story, Tell(stuck: true, reopen: false));
        Assert.Equal(story, Tell(stuck: false, reopen: true));
    }

    /// <summary>O destino acaba, ou o multiverso enche, enquanto ele está a caminho e o registro ainda não o conhece: na virada os dois voltam a si, com o que tinham, e o diário de cada um e o
    /// registro dizem por quê. O preço volta se o destino escolhido sumiu; uma linha que não coube é uma falha de quem a abriu, como em qualquer dia.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_left_on_a_collision_day_comes_back_if_there_is_nowhere_to_arrive(bool full)
    {
        using var host = new MultiverseHost(rules: Rules with { MaxUniverses = 3 });
        host.Live(4);
        var (other, gone) = (Line(host, "Irmã"), Line(host, "Acabado", 3 * DayMs));
        Assert.True(host.Service.StartIncursion(new StartIncursionRequest(other)).Ok);
        host.LiveWaiting(0, hours: 10);
        host.Host.Clock.Tick(host.World, 100);
        var world = host.World;
        var pair = Adults(world).Take(2).ToArray();
        foreach (var npc in pair) Ready(world, npc, ArrivalSpot.For(world, npc).Cell);
        pair[0].SetHealth(90 - Price); // já pagou
        (int alive, long supply) = (world.AliveNpcIndex.Alive.Count, WorldEnding.Coin(world));
        Ask(world, pair[0].Id, full ? null : SeedOf(host, gone), full ? 2 * DayMs : null, with: [pair[1].Id], costs: [$"carrier.health:{Price}"]);
        host.Host.Clock.Tick(world, 100);
        Assert.All(pair, n => Assert.True(n.IsAway));
        if (!full) Finish(host, gone);
        Advance(host, WorldMillis.PerHour - 200);
        host.LiveWaiting(0, hours: MultiverseHost.Day - world.CurrentDate.Hour);
        pair = [.. pair.Select(n => world.FindNpc(n.Id)!)];
        Assert.All(pair, n => Assert.True(n.IsAlive && !n.IsAway));
        Assert.Equal(new[] { full ? 90 - Price : 90, 90 }, pair.Select(n => n.Health));
        Assert.Equal((alive, supply), (world.AliveNpcIndex.Alive.Count, WorldEnding.Coin(world)));
        Assert.Empty(world.Multiverse!.Absent);
        Assert.DoesNotContain(host.Service.Registry()!.Crossings, c => c.To == gone);
        Assert.Equal(3, host.Service.Registry()!.Universes.Count);
        string why = CrossingRoll.Tell(full ? CrossingRefusal.Full : CrossingRefusal.Gone);
        Assert.Equal(pair.Select(n => $"{n.Name}: {why}"), host.Service.Timeline(host.Library.CurrentId, 50)!.Events.Where(e => e.Kind == "crossing.refused").Select(e => e.Payload));
        Assert.All(pair, n => Assert.Single(PlayerDiary.Of(world, n, Player, null, null), e => e.Text?.EndsWith(why, StringComparison.Ordinal) == true));
        host.LiveWaiting(0, hours: 1);
        Assert.True(host.Gateway.Embody(Player, pair[1].Id, PossessionMode.Common));
        Assert.Contains(why, System.Text.Json.JsonSerializer.Serialize(host.Gateway.Diary(Player).Body, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), StringComparison.Ordinal);
    }

    /// <summary>O mundo de onde saíram acaba na mesma virada em que o registro os conheceria. Quem ia para um terceiro universo chega lá como se nada fosse; quem ia para o outro lado da colisão
    /// chega a ele: vive, se é ele que fica, ou acaba com ele. Ninguém some, ninguém se repete.</summary>
    [Theory]
    [InlineData("fusao")]
    [InlineData("aniquilacao")]
    public void Origin_that_ends_before_the_turn_loses_and_repeats_nobody_on_the_way(string outcome)
    {
        using var host = new MultiverseHost(rules: Rules, population: 16);
        host.Live(4);
        var home = host.Library.CurrentId;
        var (other, third) = (Line(host, "Irmã"), Line(host, "Longe", 3 * DayMs));
        Assert.True(host.Service.StartIncursion(new StartIncursionRequest(other)).Ok);
        string id = Assert.Single(host.Service.Incursions()).Id;
        bool merged = outcome == "fusao";
        if (merged) // é o de cá que acaba; na aniquilação os dois acabam, e o outro primeiro
        {
            host.Service.MendIncursion(id, 0.01);
            IncursionHostTests.Wear(host, home);
        }
        Assert.True(host.Service.EndIncursion(id, outcome).Ok);
        host.LiveWaiting(0, hours: 10);
        host.Host.Clock.Tick(host.World, 100);
        var world = host.World;
        ulong seed = world.Seed;
        var pair = Adults(world).Take(2).Select(n => n.Id).ToArray();
        int people = world.AliveNpcIndex.Alive.Count + host.Library.LoadDormant(other).AliveNpcIndex.Alive.Count;
        foreach (var npc in pair) Ready(world, world.FindNpc(npc)!, ArrivalSpot.For(world, world.FindNpc(npc)!).Cell);
        Ask(world, pair[0], SeedOf(host, third));
        Ask(world, pair[1], SeedOf(host, other));
        host.Host.Clock.Tick(world, 100);
        Assert.Equal(pair, world.Multiverse!.Absent.Where(a => a.Bound is not null).Select(a => a.Home));
        Advance(host, WorldMillis.PerHour - 200);
        host.LiveFlight();
        host.LiveWaiting(1);

        var registry = host.Service.Registry()!;
        Assert.NotNull(registry.Find(home)!.Ended);
        var gone = host.Library.LoadDormant(home);
        Assert.All(gone.Multiverse!.Absent, a => Assert.True(a is { InTransit: null, Bound: null }));
        Assert.All(pair, n => Assert.True(gone.FindNpc(n) is { IsAway: true, DeathDate: null }));
        var far = Assert.Single(registry.Crossings, c => c.Person == pair[0] && c.Home == home);
        Assert.Equal((third, pair[0]), (far.To, far.Waiting!.FromBody)); // espera a vez de o terceiro ser vivido
        Assert.Empty(Bodies(host.World, pair[0]));
        if (merged)
        {
            Assert.Equal(other, host.Library.CurrentId);
            Assert.True(Assert.Single(Bodies(host.World, pair[1])).IsAlive);
            Assert.Equal(people - 1, host.World.AliveNpcIndex.Alive.Count);
            return;
        }
        Assert.NotNull(registry.Find(other)!.Ended);
        Assert.DoesNotContain(registry.Crossings, c => c.To == other && c.Waiting is not null); // o registro não promete a ninguém um universo que já acabou
        Assert.NotNull(Assert.Single(Bodies(host.World, pair[1]).Concat(Bodies(host.Library.LoadDormant(other), pair[1]))).DeathDate);

        Npc[] Bodies(WorldState at, NpcId person) =>
            [.. at.Multiverse!.Travelers.Where(t => t.HomeSeed == seed && t.Home == person).Select(t => at.FindNpc(t.Body)).OfType<Npc>().Where(n => !n.IsAway)];
    }

    /// <summary>Quem passou num dia de colisão, para quem fica, é quem passou em qualquer outro dia: a casa o conta, o emprego vagou, quem dependia dele tem quem cuide, e os seus o procuram.
    /// Ninguém o dá por morto.</summary>
    [Fact]
    public void Who_is_on_the_way_is_missed_like_any_traveller_and_never_mourned()
    {
        static string Left(bool collision)
        {
            using var host = new MultiverseHost(rules: Rules, population: 24);
            host.Live(4);
            var line = Line(host, "Irmã");
            host.LiveHours(10);
            host.Host.Clock.Tick(host.World, 100);
            var world = host.World;
            if (collision) Assert.True(host.Service.StartIncursion(new StartIncursionRequest(line)).Ok);
            var npc = Adults(world).OrderByDescending(n => (n.Household is { } h ? world.FindHousehold(h)!.Members.Count(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) < 12) : 0) + (n.Employer is null ? 0 : 100)).ThenBy(n => n.Id.Value).First();
            Assert.NotNull(npc.Employer);
            var home = npc.Household!.Value;
            Ready(world, npc, ArrivalSpot.For(world, npc).Cell);
            Ask(world, npc.Id, SeedOf(host, line));
            host.Host.Clock.Tick(world, 100);

            Assert.Equal(collision, world.Multiverse!.Absent.Single(a => a.Home == npc.Id).Bound is not null);
            Assert.True(npc is { IsAway: true, DeathDate: null, Employer: null });
            Assert.Contains(npc.Id, world.FindHousehold(home)!.Members);
            string search = string.Join(';', world.Scheduler.Snapshot().Where(e => e.SystemName == "player-search").Select(e => $"{e.TargetMs} {e.Payload}"));
            Assert.Contains($"{npc.Id.Value}|", search, StringComparison.Ordinal);
            Assert.DoesNotContain(world.Facts, f => f.Kind == WorldEventKind.Death && f.Participants.Contains(npc.Id));
            return string.Join('\n', world.Npcs.Select(n => $"{n.Id.Value} {n.IsAlive} {n.Household} {n.Employer} {n.Spouse}")
                .Concat(world.Facts.Where(f => f.Participants.Contains(npc.Id)).Select(f => $"{f.Tick} {f.Kind}"))
                .Concat(world.CanonicalMemories.Where(m => m.OriginTick == world.CurrentDate.TotalHours).Select(m => $"{m.OwnerId} {m.Content}")).Append(search));
        }
        Assert.Equal(Left(collision: false), Left(collision: true));
    }
}
