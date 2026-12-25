using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Extraordinary;

/// <summary>#614: a viagem parte de onde o corpo está; por isso quem se teletransporta de dentro de um prédio tem de estar no destino, e não mais lá dentro.</summary>
public class TeleportLeavesBuilding614Tests
{
    [Fact]
    public void Who_teleports_from_inside_a_building_is_at_the_destination_and_no_longer_inside()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 50);
        var inside = world.Npcs.Where(n => n.IsAlive && n.Interior is not null).ToList();
        Assert.NotEmpty(inside);
        var free = Enumerable.Range(0, world.Map.Width).SelectMany(x => Enumerable.Range(0, world.Map.Height).Select(y => new CellCoord(x, y)))
            .First(c => TeleportMechanic.DestinationError(world, c) is null);
        foreach (var npc in inside)
        {
            TeleportMechanic.Move(world, new TickContext(world, world.Rng, world.Scheduler), npc, free);
            Assert.Null(npc.Interior);
            Assert.Equal((free, free), (npc.CurrentLocation, PlayerGround.PoseOf(world, npc)));
        }
    }
}
