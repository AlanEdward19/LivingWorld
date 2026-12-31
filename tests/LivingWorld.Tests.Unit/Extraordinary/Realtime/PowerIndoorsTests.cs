using System.Text.Json;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Objects;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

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

    private static (Building House, CachedRooms Rooms) House(PowerArena a, Func<CachedRooms, bool> has, Func<Building, bool>? where = null) =>
        a.World.Buildings.Where(b => b.Position is not null && b.CompletedAtTick <= a.World.CurrentDate.TotalHours && (where is null || where(b))).OrderBy(b => b.Id.Value)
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

    [Fact]
    public void The_shot_leaves_from_the_cell_and_storey_of_the_body_in_each_room()
    {
        var a = Arena("projétil");
        var (house, rooms) = House(a, r => r.Floors.Sum(f => f.Rooms.Count) >= 3);
        var origin = house.Position!.Value;
        var spots = rooms.Floors.SelectMany((f, level) => f.Rooms.Select(r => (Floor: level, Cell: r.Cells[0]))).Take(3).ToList();
        Assert.Equal(3, spots.Distinct().Count());
        foreach (var (floor, cell) in spots)
        {
            Put(a.Hero, house, cell, floor);
            var from = PowerShots.Muzzle(a.World, a.Hero);
            Assert.Equal((origin.X + cell.X + 0.5, origin.Y + cell.Y + 0.5), (from.X, from.Y));
            Assert.Equal(floor * WorldScale.FloorMeters + 1.2, from.H, 9);
        }
    }

    /// <summary>O posto de trabalho no campo guarda o prédio com a célula fora da planta: o corpo está ao ar livre, ali, e não no lugar do prédio.</summary>
    [Fact]
    public void Who_works_in_the_field_is_hit_where_the_body_stands()
    {
        var a = Arena("explosão");
        var center = PlayerGround.PoseOf(a.World, a.Other);
        a.ClearOutdoors(center, 12);
        var (farm, _) = House(a, _ => true, b => Math.Abs(b.Position!.Value.X - center.X) + Math.Abs(b.Position!.Value.Y - center.Y) > 20);
        var workers = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id).Take(2).ToList();
        void Work(Npc npc, CellCoord place, CellCoord stand)
        {
            Place(a.World, npc, place);
            Put(npc, farm, new CellCoord(stand.X - farm.Position!.Value.X, stand.Y - farm.Position!.Value.Y));
            npc.SetHealth(100);
        }
        Work(workers[0], farm.Position!.Value, new CellCoord(center.X, center.Y + 1)); // trabalha ao lado do estouro
        Work(workers[1], center, new CellCoord(center.X, center.Y + 12)); // o posto fica a 18 m
        Assert.True(Harm(a) > 0);
        Assert.True(workers[0].Health < 100);
        Assert.Equal(100, workers[1].Health);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_front_of_the_house_separates_the_street_from_who_is_inside(string kind)
    {
        foreach (bool fromStreet in new[] { true, false })
        {
            var a = Arena(kind);
            var (house, _) = House(a, _ => true, b => BuildingGroundIndex.Covering(a.World, PlayerGround.DoorOf(b)!.Value.Doorstep) is null);
            var (door, doorstep) = PlayerGround.DoorOf(house)!.Value;
            var origin = house.Position!.Value;
            Put(fromStreet ? a.Other : a.Hero, house, new CellCoord(door.X - origin.X, door.Y - origin.Y));
            Place(a.World, fromStreet ? a.Hero : a.Other, doorstep);
            Assert.Equal(0, Harm(a));
        }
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
            SetDoor(a, house, door, shut);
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
    public void The_roof_separates_who_is_on_it_from_who_is_in_the_house()
    {
        var a = Arena("projétil");
        var (house, rooms) = House(a, r => r.Floors[0].Rooms[0].Cells.Count > 1);
        var origin = house.Position!.Value;
        ShotPoint Over(CellCoord cell) => new(origin.X + cell.X + 0.5, origin.Y + cell.Y + 0.5, PowerMobility.HeightM(house) + 1.2);
        for (int floor = 0; floor < rooms.Floors.Length; floor++)
        {
            var cell = rooms.Floors[floor].Rooms[0].Cells[0];
            Put(a.Other, house, cell, floor);
            var below = PowerShots.Muzzle(a.World, a.Other);
            Assert.False(PowerShots.Clear(a.World, Over(cell), below));
            Assert.False(PowerShots.Clear(a.World, below, Over(cell)));
        }
        var (one, other) = (rooms.Floors[0].Rooms[0].Cells[0], rooms.Floors[0].Rooms[0].Cells[1]);
        Assert.True(PowerShots.Clear(a.World, Over(one), Over(other)));
    }

    private static PowerArena Fists() => Of(3, Bolt, "tiro", objects: ObjectCatalogTests.SampleCatalog());

    private static void SetDoor(PowerArena a, Building house, WallEdge door, bool shut)
    {
        int state = shut ? Doors.Closed : Doors.Open, start = shut ? Doors.Open : Doors.Closed;
        a.World.SetDoor(new DoorMark { Building = house.Id.Value, Ax = door.A.X, Ay = door.A.Y, Bx = door.B.X, By = door.B.Y, State = state, Why = "test" }, start);
    }

    /// <summary>O golpe comum recusado pelo motivo dado, sem mudar o mundo.</summary>
    private static void Refused(PowerArena a, string why)
    {
        string before = a.Hash();
        var done = a.Service.Strike(a.World, "alan", a.Other.Id);
        Assert.False(done.IsSuccess);
        Assert.Contains(why, done.Error);
        Assert.Equal(before, a.Hash());
    }

    [Fact]
    public void The_plain_strike_does_not_cross_a_wall_a_shut_door_a_slab_or_the_front_of_the_house()
    {
        var a = Fists();
        var (house, rooms) = House(a, r => r.Blocked[0].Any(e => Within(r, e)) && r.Floors[0].Doors.Any(d => Within(r, d.Edge)));
        var wall = rooms.Blocked[0].Where(e => Within(rooms, e)).OrderBy(e => (e.A.Y, e.A.X, e.B.Y, e.B.X)).First();
        Put(a.Hero, house, wall.A);
        Put(a.Other, house, wall.B);
        Refused(a, "parede");

        var door = rooms.Floors[0].Doors.First(d => Within(rooms, d.Edge)).Edge;
        Put(a.Hero, house, door.A);
        Put(a.Other, house, door.B);
        SetDoor(a, house, door, shut: true);
        Refused(a, "parede");
        SetDoor(a, house, door, shut: false);
        Assert.True(a.Service.Strike(a.World, "alan", a.Other.Id).IsSuccess);

        var up = Fists();
        var (tall, floors) = House(up, r => r.Floors.Length > 1);
        var cell = floors.Floors[1].Rooms[0].Cells.First(c => floors.RoomAt(0, c) is not null);
        Put(up.Hero, tall, cell);
        Put(up.Other, tall, cell, 1);
        Refused(up, "alcance");

        var street = Fists();
        var (home, _) = House(street, _ => true, b => BuildingGroundIndex.Covering(street.World, PlayerGround.DoorOf(b)!.Value.Doorstep) is null);
        var (front, doorstep) = PlayerGround.DoorOf(home)!.Value;
        Place(street.World, street.Hero, doorstep);
        Put(street.Other, home, new CellCoord(front.X - home.Position!.Value.X, front.Y - home.Position!.Value.Y));
        SetDoor(street, home, Doors.FrontOf(home)!.Value, shut: true);
        Refused(street, "parede");
        SetDoor(street, home, Doors.FrontOf(home)!.Value, shut: false);
        Assert.True(street.Service.Strike(street.World, "alan", street.Other.Id).IsSuccess); // quem está na soleira alcança quem está à porta aberta
    }

    /// <summary>O corpo do jogador no térreo não guarda o prédio, só a célula: a parede vale do mesmo jeito.</summary>
    [Fact]
    public void Two_player_bodies_on_the_ground_floor_do_not_strike_through_a_wall_but_do_through_an_open_door()
    {
        var a = Fists();
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bruno", PossessionMode.Full).IsSuccess);
        var (house, rooms) = House(a, r => r.Blocked[0].Any(e => Within(r, e)) && r.Floors[0].Doors.Any(d => Within(r, d.Edge)),
            b => BuildingGroundIndex.Covering(a.World, PlayerGround.DoorOf(b)!.Value.Doorstep) is null);
        var origin = house.Position!.Value;
        void Stand(CellCoord hero, CellCoord other)
        {
            Place(a.World, a.Hero, hero);
            Place(a.World, a.Other, other);
            Assert.True(a.Hero.Interior is null && a.Other.Interior is null);
        }
        CellCoord World(CellCoord local) => new(origin.X + local.X, origin.Y + local.Y);

        var wall = rooms.Blocked[0].Where(e => Within(rooms, e)).OrderBy(e => (e.A.Y, e.A.X, e.B.Y, e.B.X)).First();
        Stand(World(wall.A), World(wall.B));
        Refused(a, "parede");

        var (front, doorstep) = PlayerGround.DoorOf(house)!.Value;
        var side = front.X == doorstep.X ? new CellCoord(1, 0) : new CellCoord(0, 1);
        var beside = new[] { 1, -1 }.Select(d => (In: new CellCoord(front.X + side.X * d, front.Y + side.Y * d), Out: new CellCoord(doorstep.X + side.X * d, doorstep.Y + side.Y * d)))
            .First(p => BuildingGroundIndex.Covering(a.World, p.In)?.Id == house.Id && BuildingGroundIndex.Covering(a.World, p.Out) is null);
        SetDoor(a, house, Doors.FrontOf(house)!.Value, shut: false);
        Stand(beside.In, beside.Out); // a parede de fora, ao lado da porta aberta
        Refused(a, "parede");

        SetDoor(a, house, Doors.FrontOf(house)!.Value, shut: true);
        Stand(front, doorstep);
        Refused(a, "parede");
        SetDoor(a, house, Doors.FrontOf(house)!.Value, shut: false);
        Assert.True(a.Service.Strike(a.World, "alan", a.Other.Id).IsSuccess);

        var door = rooms.Floors[0].Doors.First(d => Within(rooms, d.Edge)).Edge;
        SetDoor(a, house, door, shut: false);
        Stand(World(door.B), World(door.A));
        Assert.True(a.Service.Strike(a.World, "bruno", a.Hero.Id).IsSuccess);
    }

    [Fact]
    public void Who_hits_back_misses_when_a_wall_came_between()
    {
        foreach (bool walled in new[] { true, false })
        {
            var a = Fists();
            var (house, rooms) = House(a, r => r.Blocked[0].Any(e => Within(r, e)));
            var wall = rooms.Blocked[0].Where(e => Within(rooms, e)).OrderBy(e => (e.A.Y, e.A.X, e.B.Y, e.B.X)).First();
            Put(a.Other, house, wall.A);
            Put(a.Hero, house, walled ? wall.B : wall.A);
            long at = PlayerCombat.ScheduleRetaliation(a.World, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);
            PlayerCombat.OnWake(a.World, a.Ctx, a.Other, at);
            Assert.Equal(walled ? CombatOutcome.Missed : CombatOutcome.Hit, a.Hero.Combat!.LastIncoming);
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

    /// <summary>#1053: a testemunha dentro do mesmo prédio enxerga pela planta: a parede do cômodo e a laje escondem, a não ser de quem vê através delas.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void In_the_same_house_only_who_has_a_clear_line_sees_the_power(bool sighted, bool player)
    {
        var a = Of(3, Bolt + ", " + Power("olho", "\"perception.see-through:20\"", mode: "Passive"), "tiro", player: player, objects: ObjectCatalogTests.SampleCatalog());
        a.Other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        if (sighted) Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "olho").IsSuccess);
        var (house, rooms) = House(a, r => r.Blocked[0].Any(e => Within(r, e)));
        var wall = rooms.Blocked[0].Where(e => Within(rooms, e)).OrderBy(e => (e.A.Y, e.A.X, e.B.Y, e.B.X)).First();
        Put(a.Hero, house, wall.A);
        Put(a.Other, house, wall.A);
        Assert.True(PowerWitness.Sees(a.World, a.Other, a.Hero)); // no mesmo cômodo
        Put(a.Other, house, wall.B);
        Assert.Equal(sighted, PowerWitness.Sees(a.World, a.Other, a.Hero));

        (house, rooms) = House(a, r => r.Floors.Length >= 2);
        var cell = rooms.Floors[0].Rooms[0].Cells[0];
        Put(a.Hero, house, cell);
        Put(a.Other, house, rooms.Floors[1].Rooms[0].Cells[0], 1);
        Assert.Equal(sighted, PowerWitness.Sees(a.World, a.Other, a.Hero));
    }
}
