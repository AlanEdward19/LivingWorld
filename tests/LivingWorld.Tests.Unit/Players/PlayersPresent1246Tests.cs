using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1246: quantos jogadores estão no mundo é um número mantido, igual ao que a varredura de antes contava, e lido sem a trava do mundo.</summary>
public class PlayersPresent1246Tests
{
    /// <summary>A conta de antes: uma volta por todos.</summary>
    private static int Swept(WorldState world) => world.Npcs.Count(n => n.IsAlive && n.ControllerId is not null);

    private static void Present(int expected, WorldState world)
    {
        Assert.Equal(expected, PlayerService.PlayersPresent(world));
        Assert.Equal(expected, Swept(world));
    }

    private static NpcId[] Two(WorldState world) =>
        [.. world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18).Take(2).Select(n => n.Id)];

    [Fact]
    public void Counting_survives_people_being_born_and_leaving_at_the_same_time()
    {
        var world = PlayerAbsenceTests.Village(12460).World;
        var person = world.Npcs[^1];
        Exception? failure = null;
        long counted = 0;
        using var stop = new CancellationTokenSource();
        var reader = new Thread(() =>
        {
            try
            {
                for (; !stop.IsCancellationRequested; Interlocked.Increment(ref counted)) Assert.Equal(0, PlayerService.PlayersPresent(world));
            }
            catch (Exception e) { failure = e; }
        });
        reader.Start();
        for (int i = 0; i < 20_000 || Interlocked.Read(ref counted) < 1_000; i++)
        {
            if (failure is not null) break;
            world.RemoveNpc(person.Id);
            world.AddNpc(person);
        }
        stop.Cancel();
        reader.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void Taking_switching_and_releasing_a_body_keep_the_count()
    {
        var arm = PlayerAbsenceTests.Village(12461);
        var (world, people) = (arm.World, Two(arm.World));
        Present(0, world);
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, people[0], "um").IsSuccess);
        Present(1, world);
        Assert.False(PlayerCommands.Incarnate(world, arm.Ctx, people[0], "dois").IsSuccess);
        Present(1, world);
        Assert.True(PlayerCommands.Switch(world, arm.Ctx, people[1], "um").IsSuccess);
        Present(1, world);
        Assert.True(PlayerCommands.Incarnate(world, arm.Ctx, people[0], "dois").IsSuccess);
        Present(2, world);
        Assert.True(PlayerCommands.Logout(world, arm.Ctx, "um").IsSuccess);
        Present(1, world);
        Assert.True(PlayerCommands.Logout(world, arm.Ctx, "dois").IsSuccess);
        Present(0, world);
    }

    [Fact]
    public void A_body_that_dies_stops_counting_at_that_instant()
    {
        var arm = PlayerAbsenceTests.Village(12462);
        var people = Two(arm.World);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, people[0], "um").IsSuccess);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, people[1], "dois").IsSuccess);

        arm.World.FindNpc(people[0])!.Die(arm.World.CurrentDate); // antes mesmo de o motor o tirar do índice dos vivos
        Present(1, arm.World);
        NpcDeath.Apply(arm.World, arm.Ctx, arm.World.FindNpc(people[1])!, WorldEventKind.Death);
        Present(0, arm.World);
    }

    [Fact]
    public void Leaving_the_world_and_coming_back_keep_the_count()
    {
        var arm = PlayerAbsenceTests.Village(12463, new PlayerRules());
        var npc = arm.World.FindNpc(Two(arm.World)[0])!;
        npc.MarkPlayerCharacter("um");
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "um").IsSuccess);
        Present(1, arm.World);
        Assert.True(PlayerCommands.Logout(arm.World, arm.Ctx, "um").IsSuccess);
        Assert.NotNull(npc.AwaySinceMs); // o personagem próprio sai do mundo
        Present(0, arm.World);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "um").IsSuccess);
        Assert.Null(npc.AwaySinceMs);
        Present(1, arm.World);
    }

    [Fact]
    public void A_saved_world_reopens_with_the_same_count_and_the_same_hash()
    {
        var arm = PlayerAbsenceTests.Village(12464);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, Two(arm.World)[0], "um").IsSuccess);
        string before = WorldSnapshot.CanonicalHash(arm.World);
        Present(1, arm.World);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(arm.World));

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(arm.World));
        Present(1, reopened);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(reopened));
        reopened.FindNpc(Two(reopened)[0])!.Disappear(reopened.CurrentDate.TotalHours);
        Present(0, reopened);
        Present(1, arm.World); // o mundo de onde veio o save é outro
    }
}
