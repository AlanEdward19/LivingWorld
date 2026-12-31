using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#869: o motor diz em que andar e célula o fogo começou, pela espécie da causa e pela casa como ela é; quem desenha não inventa.</summary>
public class FireSeatTests
{
    private static readonly WorldState World = Sandbox();

    /// <summary>A casa do sandbox, que é de luz elétrica, com a causa da candeia somada: o lugar dela sai da mesma planta.</summary>
    private static WorldState Sandbox()
    {
        var scenario = SandboxFixtures.Parse();
        scenario["Fire"]!["Causes"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject { ["Id"] = "candeia", ["Kind"] = FireCause.Lamp, ["Rate"] = 0.002, ["HeatPm"] = 60 });
        return ScenarioLoaderV2.LoadWorld(scenario.ToJsonString()).Value.World;
    }

    private static ActiveFire Lit(Building house, string cause, long parent = 0, long id = 5) =>
        new() { Id = id, Kind = FireTarget.Building, Target = house.Id.Value, Cause = cause, Parent = parent, HeatPm = 300 };

    private static string CauseOf(string kind) => World.FireRules!.Causes.First(c => c.Kind == kind).Id;

    private static IEnumerable<Building> Homes() => World.Buildings.Where(b => World.Households.Any(h => h.Dwelling == b.Id));

    [Fact]
    public void A_kitchen_fire_starts_at_the_piece_where_food_is_made()
    {
        int checked_ = 0;
        foreach (var house in Homes())
        {
            var stoves = HomeFurniture.Of(house, World.ObjectCatalog!).Where(p => p.Spot is not null && World.ObjectCatalog!.Find(p.Id)!.Uses?.Any(u => u.Produces is { Count: > 0 }) == true).ToList();
            var seat = FireSeat.Of(World, Lit(house, CauseOf(FireCause.Hearth)))!;
            Assert.Contains(BuildingLayoutCache.Of(house).Layout.FloorLayouts[seat.Floor].Cells, c => c.Cell == seat.Cell);
            if (stoves.Count == 0) continue;
            Assert.Contains(stoves, p => p.Spot!.Value.Floor == seat.Floor && p.Spot.Value.Cell == seat.Cell);
            checked_++;
        }

        Assert.True(checked_ > 0, "nenhuma casa com fogão");
    }

    [Theory]
    [InlineData(FireCause.Heating)]
    [InlineData(FireCause.Lamp)]
    public void The_fire_that_warms_the_night_and_the_lamp_by_the_bed_start_where_they_sleep(string cause)
    {
        int checked_ = 0;
        foreach (var house in Homes())
        {
            var seat = FireSeat.Of(World, Lit(house, CauseOf(cause)))!;
            var room = BuildingRooms.Of(house, World.ObjectCatalog!).Floors[seat.Floor].Rooms.FirstOrDefault(r => r.Cells.Contains(seat.Cell));
            if (room is null || World.ObjectCatalog!.Rooms!.Kinds.First(k => k.Id == room.Kind) is not { } kind) continue;
            Assert.Contains((int)LivingWorld.Domain.Behavior.ActionType.Sleep, kind.Uses);
            checked_++;
        }

        Assert.True(checked_ > 0, "nenhuma casa com quarto");
    }

    [Fact]
    public void Arson_starts_at_the_street_door_and_what_comes_from_outside_starts_under_the_roof()
    {
        foreach (var house in Homes())
        {
            var top = BuildingLayoutCache.Of(house).Layout.Floors - 1;
            var (door, _) = PlayerGround.DoorOf(house)!.Value;
            Assert.Equal(new FireSeat(0, new CellCoord(door.X - house.Position!.Value.X, door.Y - house.Position.Value.Y)), FireSeat.Of(World, Lit(house, CauseOf(FireCause.Arson))));
            Assert.Equal(top, FireSeat.Of(World, Lit(house, CauseOf(FireCause.Lightning)))!.Floor);
            Assert.Equal(top, FireSeat.Of(World, Lit(house, "meteoro"))!.Floor); // causa livre, de outro sistema
            Assert.Equal(top, FireSeat.Of(World, Lit(house, CauseOf(FireCause.Hearth), parent: 3))!.Floor); // a fagulha do vizinho cai no telhado, qualquer que seja a causa do primeiro
        }
    }

    [Fact]
    public void The_seat_is_read_only_and_the_same_after_reopening_and_the_open_field_has_none()
    {
        string before = WorldSnapshot.Serialize(World);
        var again = WorldSnapshot.Deserialize(before);
        foreach (var house in Homes())
            foreach (var cause in World.FireRules!.Causes)
                Assert.Equal(FireSeat.Of(World, Lit(house, cause.Id)), FireSeat.Of(again, Lit(house, cause.Id)));
        Assert.Equal(before, WorldSnapshot.Serialize(World));
        Assert.Null(FireSeat.Of(World, new ActiveFire { Id = 1, Kind = FireTarget.Woods, Cause = CauseOf(FireCause.Lightning) }));
    }
}
