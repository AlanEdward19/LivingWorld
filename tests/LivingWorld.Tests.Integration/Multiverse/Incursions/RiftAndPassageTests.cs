using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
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
        foreach (var id in new[] { me.Id, drifter.Id }) world.TouchMultiverse().Request(new CrossingRequest(id, world.CurrentDate.TotalMilliseconds, "fenda", RiftTo: seed));
        host.LiveHours(1);
        host.WaitCollision();

        Assert.Same(world, host.World);
        Assert.Empty(world.Multiverse!.Requests);
        Assert.True(me.IsAlive && !me.IsAway);
        Assert.True(drifter.IsAway);
        var gone = Assert.Single(host.Service.Registry()!.Crossings, c => c.To == other);
        Assert.Equal((drifter.Id, health, coin), (gone.Waiting!.FromBody, gone.Waiting.Body.Health, gone.Waiting.Coin));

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
        if (midnight) host.Host.Clock.Tick(host.World, WorldMillis.PerHour - 3000);
        var me = Embodied(host);
        Assert.Equal(MultiverseService.Preparing, host.Service.Enter(gone, host.Service.VoyagerOf(Player)).Value!.Stage);
        Assert.Equal(90 - Price, me.Health);
        Finish(host, gone);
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
        Assert.Equal(90, me.Health);
    }
}
