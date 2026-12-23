using System.Text.Json;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Tests.Unit.Objects;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#722: o poder usado dentro de casa. A parede do cômodo, a porta fechada e a laje param o disparo e abrigam quem está do outro lado; a porta
/// aberta deixa passar; quem está na casa chega ao cliente com o poder que mostra.</summary>
public class PowerIndoorsTests
{
    private const string Cast = "\"Cast\": { \"EffectId\": \"risco\", \"DurationMs\": 400 }";
    private static readonly string Bolt = Power("tiro", "\"combat.projectile:fogo:24:40:20\"", extra: Cast);
    private static readonly string Ray = Power("tiro", "\"combat.beam:luz:40:20\"", extra: Cast);
    private static readonly string Bang = Power("tiro", "\"combat.burst:fogo:6:40:20\"", extra: Cast);

    public static TheoryData<string> Kinds => new() { "projétil", "feixe", "explosão" };

    private static PowerArena Arena(string kind) =>
        Of(3, kind switch { "feixe" => Ray, "explosão" => Bang, _ => Bolt }, "tiro", player: false, objects: ObjectCatalogTests.SampleCatalog());

    private static (Building House, CachedRooms Rooms) House(PowerArena a, Func<CachedRooms, bool> has) =>
        a.World.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Id.Value)
            .Select(b => (b, BuildingRooms.Of(b, a.World.ObjectCatalog))).First(h => has(h.Item2));

    private static bool Within(CachedRooms rooms, WallEdge edge) => rooms.RoomAt(0, edge.A) is not null && rooms.RoomAt(0, edge.B) is not null;

    private static void Put(Npc npc, Building house, CellCoord cell, int floor = 0) => npc.EnterBuilding(house.Id, new FloorLevel(floor), cell);

    private static int Harm(PowerArena a)
    {
        a.Fast(0);
        a.Other.SetHealth(100);
        var used = PowerCommands.Use(a.World, a.Ctx, a.Hero, "tiro", a.Other.Id, null);
        Assert.True(used.IsSuccess && used.Value!.Applied, used.Error ?? used.Value?.Reason);
        a.Fast(1000);
        return 100 - a.Other.Health;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_wall_between_two_rooms_shelters_who_is_behind_it(string kind)
    {
        var a = Arena(kind);
        var (house, rooms) = House(a, r => r.Blocked[0].Any(e => Within(r, e)));
        var wall = rooms.Blocked[0].Where(e => Within(rooms, e)).OrderBy(e => (e.A.Y, e.A.X, e.B.Y, e.B.X)).First();
        Put(a.Hero, house, wall.A);
        Put(a.Other, house, wall.B);
        Assert.Equal(0, Harm(a));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_open_door_lets_it_through_and_the_shut_one_stops_it(string kind)
    {
        foreach (bool shut in new[] { false, true })
        {
            var a = Arena(kind);
            var (house, rooms) = House(a, r => r.Floors[0].Doors.Any(d => Within(r, d.Edge)));
            var door = rooms.Floors[0].Doors.First(d => Within(rooms, d.Edge)).Edge;
            int state = shut ? Doors.Closed : Doors.Open, start = shut ? Doors.Open : Doors.Closed;
            a.World.SetDoor(new DoorMark { Building = house.Id.Value, Ax = door.A.X, Ay = door.A.Y, Bx = door.B.X, By = door.B.Y, State = state, Why = "test" }, start);
            Put(a.Hero, house, door.A);
            Put(a.Other, house, door.B);
            if (shut) Assert.Equal(0, Harm(a));
            else Assert.True(Harm(a) > 0);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_floor_slab_separates_the_storeys(string kind)
    {
        foreach (int above in new[] { 0, 1 })
        {
            var a = Arena(kind);
            var (house, rooms) = House(a, r => r.Floors.Length > 1);
            var cell = rooms.Floors[1].Rooms[0].Cells.First(c => rooms.RoomAt(0, c) is not null);
            Put(a.Hero, house, cell);
            Put(a.Other, house, cell, above);
            if (above == 1) Assert.Equal(0, Harm(a));
            else Assert.True(Harm(a) > 0);
        }
    }

    [Fact]
    public void The_shown_hit_carries_the_height_of_the_storey()
    {
        var a = Arena("feixe");
        var (house, rooms) = House(a, r => r.Floors.Length > 1);
        var cell = rooms.Floors[1].Rooms[0].Cells[0];
        Put(a.Hero, house, cell, 1);
        Put(a.Other, house, cell, 1);
        a.Fast(0);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "tiro", a.Other.Id, null).Value!.Applied);
        Assert.Equal((long)(WorldScale.FloorMeters * 1000) + 1200, Assert.Single(a.State.Runtime!.Casts!).Strike!.H);
    }

    [Fact]
    public void The_occupant_shows_its_power_while_it_lasts_and_who_has_none_sends_nothing()
    {
        var a = Arena("feixe");
        var (house, rooms) = House(a, r => r.Floors[0].Rooms[0].Cells.Count > 1);
        Put(a.Hero, house, rooms.Floors[0].Rooms[0].Cells[0]);
        Put(a.Other, house, rooms.Floors[0].Rooms[0].Cells[1]);
        a.Fast(0);
        var before = InteriorProjector.BuildOccupants(a.World, house.Id)!;
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "tiro", a.Other.Id, null).Value!.Applied);
        var after = InteriorProjector.BuildOccupants(a.World, house.Id)!;
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var hero = after.Single(o => o.Npc == a.Hero.Id);
        Assert.Contains("\"effectId\":\"risco\"", JsonSerializer.Serialize(hero, web));
        Assert.DoesNotContain("\"power\"", JsonSerializer.Serialize(after.Single(o => o.Npc == a.Other.Id), web));
        Assert.NotEqual(before.Single(o => o.Npc == a.Hero.Id).Power, hero.Power);
        Assert.Equal(hero.Power, InteriorProjector.Build(a.World, house.Id).Value!.Occupants.Single(o => o.Npc == a.Hero.Id).Power);

        a.Fast(1000);
        Assert.DoesNotContain("risco", JsonSerializer.Serialize(InteriorProjector.BuildOccupants(a.World, house.Id)!, web));
    }
}
