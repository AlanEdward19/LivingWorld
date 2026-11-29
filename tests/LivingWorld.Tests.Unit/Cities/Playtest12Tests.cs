using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Round9Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#246 (10º teste de jogo): defeitos achados ao vivo.</summary>
public class Playtest12Tests
{
    [Fact]
    public void The_free_will_body_that_goes_to_bed_lies_in_the_bedroom_at_once_not_at_the_door_until_the_next_hour()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 21);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var rooms = BuildingRooms.Of(house, world.ObjectCatalog);
        marina.EnterBuilding(house.Id, new FloorLevel(0), rooms.Floors[0].Rooms.First(r => r.Kind == "sala").Cells.First());
        marina.SetSleep(40, world.CurrentDate.TotalHours);
        rafael.SetSleep(40, world.CurrentDate.TotalHours);

        long stop = Now(world) + 3 * WorldMillis.PerHour, slept = -1;
        while (Now(world) < stop && (slept < 0 || Now(world) < slept + 12 * 60_000))
        {
            clock.Tick(world, 250);
            if (slept < 0 && marina.CurrentAction == ActionType.Sleep) slept = Now(world);
        }

        Assert.True(slept > 0, "foi dormir");
        var inside = marina.Interior;
        Assert.NotNull(inside);
        Assert.Equal("quarto", rooms.RoomAt(inside!.Floor.Value, inside.LocalCell)?.Kind);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
    }
}
