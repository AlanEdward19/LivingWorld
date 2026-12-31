using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Integration.Multiverse;

// #1453: os outros que atravessam, e o encontro consigo mesmo.
public partial class PortalTravelTests
{
    /// <summary>Alguém livre, em pé na rua, na célula dada.</summary>
    private static void Stand(WorldState world, Npc npc, CellCoord cell)
    {
        npc.SetBodyTask(null);
        npc.SetFine(null);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
    }

    private static CellCoord Beside(WorldState world, Npc me, int cells)
    {
        var at = PlayerGround.PoseOf(world, me);
        return Enumerable.Range(-cells, 2 * cells + 1).SelectMany(x => Enumerable.Range(-cells, 2 * cells + 1).Select(y => new CellCoord(at.X + x, at.Y + y)))
            .Where(c => Math.Max(Math.Abs(c.X - at.X), Math.Abs(c.Y - at.Y)) == cells && PlayerGround.CrowdAt(world, me, c, 0, null, out _) == 0 && PlayerWalk.Route(world, me, 0, at, c, cell => PlayerGround.At(world, cell)) is not null)
            .First();
    }

    /// <summary>Foi ao passado e está na rua, com o outro eu à distância dada.</summary>
    private static (Npc Me, Npc Self) Together(MultiverseHost host, int cells)
    {
        var home = host.World;
        host.StepInto(Embodied(host), OpenPortal(host, PlayerCommands.ControlledBy(home, Player)!));
        Go(host, 2000, () => !ReferenceEquals(home, host.World));
        Go(host, 1500);
        var world = host.World;
        var me = PlayerCommands.ControlledBy(world, Player)!;
        var self = world.FindNpc(world.Multiverse!.LinkOf(me.Id)!.Counterpart!.Value)!;
        Stand(world, self, Beside(world, me, cells));
        return (me, self);
    }

    [Fact]
    public void Anyone_who_steps_into_an_open_portal_travels_too()
    {
        using var host = Host();
        var me = Embodied(host);
        var home = host.World;
        var portal = OpenPortal(host, me);
        var other = home.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.City == me.City && !n.IsAway);
        Stand(home, other, portal.Cell);
        Go(host, 3000, () => other.IsAway);
        Assert.True(other.IsAway); // a falta dele é sentida aqui
        Assert.Same(home, host.World); // quem joga ficou
        Assert.Equal(2, host.Service.Universes().Count);
        Assert.Equal(other.Id, home.Multiverse!.PortalOf(portal.Number)?.Last ?? other.Id);
    }

    [Fact]
    public void Who_meets_himself_is_shaken_and_remembers_it()
    {
        using var host = Host();
        var (me, self) = Together(host, 2);
        var world = host.World;
        int slept = self.SleepAt(world.CurrentDate.TotalHours);
        Go(host, 4000, () => world.Multiverse!.MeetingOf(me.Id) is { SelfKnows: true });
        var met = world.Multiverse!.MeetingOf(me.Id)!;
        Assert.True(met.BodyKnows && met.SelfKnows);
        Assert.NotEqual(MeetingDepth.None, met.Depth);
        Assert.True(self.SleepAt(world.CurrentDate.TotalHours) < slept);
        Assert.Contains(world.CanonicalMemories, m => m.OwnerId == self.Id && m.Content.Contains("o seu próprio rosto", StringComparison.Ordinal));
        Assert.Contains(world.EventLog, e => e.Kind == WorldEventKind.SelfMet);
        var seen = host.Service.Passages(Player)!.Self!;
        Assert.Equal(self.Id.Value, seen.NpcId);
        Assert.InRange(seen.BehindMs!.Value, 1, 60 * DayMs); // o de cá ainda vai viver esses dias

        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void Far_away_nobody_recognizes_a_face()
    {
        using var host = Host();
        var (me, _) = Together(host, 2);
        var world = host.World;
        Assert.InRange(world.Players.CellM, 0.1, 3);
        var self = world.FindNpc(world.Multiverse!.MeetingOf(me.Id)!.Self)!;
        int away = (int)Math.Ceiling(MeetingRules.Default.FaceM / world.Players.CellM) + 3;
        for (int i = 0; i < 20; i++)
        {
            var at = PlayerGround.PoseOf(world, me);
            Stand(world, self, new CellCoord(at.X + away, at.Y));
            Go(host, Step);
        }
        Assert.Equal((false, false), (world.Multiverse.MeetingOf(me.Id)!.BodyKnows, world.Multiverse.MeetingOf(me.Id)!.SelfKnows));
        Assert.Null(host.Service.Passages(Player)!.Self);
    }

    [Fact]
    public void Touching_goes_deeper_than_seeing_and_each_step_is_told_once()
    {
        using var host = Host();
        var (me, self) = Together(host, 3);
        var world = host.World;
        Go(host, 3000, () => world.Multiverse!.MeetingOf(me.Id)!.Depth >= MeetingDepth.Seen);
        for (int i = 0; i < 25; i++)
        {
            Stand(world, self, PlayerGround.PoseOf(world, me));
            Go(host, Step);
        }
        Assert.Equal(MeetingDepth.Touched, world.Multiverse!.MeetingOf(me.Id)!.Depth);
        var told = world.EventLog.Where(e => e.Kind == WorldEventKind.SelfMet).Select(e => e.Payload).ToList();
        Assert.Equal(told.Distinct().Count(), told.Count);
    }
}
