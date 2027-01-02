using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1504: parede (ou porta fechada) entre o peito e o alvo tira o alvo: o móvel fica marcado (<c>behind</c>), a pessoa sai da oferta.</summary>
public class BehindWall1504Tests
{
    private sealed record Setup(WorldState World, Npc Body, Npc Other, Building Home, CellCoord Origin, CachedRooms Rooms, int Bed, CellCoord BedCell)
    {
        public InteractionOffer BedOffer() => PlayerInteractions.Offers(World, Body).Single(o => o.Kind == "object" && o.Id == Home.Id.Value * 1000 + Bed);

        public bool Sees(Npc other) => PlayerInteractions.Offers(World, Body).Any(o => o.Kind == "person" && o.Id == other.Id.Value);

        public void InnerDoors(int state)
        {
            foreach (var door in Rooms.Floors[0].Doors) Door(door.Edge, state, Doors.Closed + Doors.Open - state);
        }

        public void Door(WallEdge edge, int state, int start) => World.SetDoor(new DoorMark
        { Building = Home.Id.Value, Floor = 0, Ax = edge.A.X, Ay = edge.A.Y, Bx = edge.B.X, By = edge.B.Y, State = state, Why = "test" }, start);

        public void Put(Npc npc, CellCoord local)
        {
            var cell = new CellCoord(Origin.X + local.X, Origin.Y + local.Y);
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.MoveTo(cell, 0);
            if (BuildingLayoutCache.Of(Home).CoversGround(local)) npc.EnterBuilding(Home.Id, new FloorLevel(0), local);
            npc.SetFine(new FinePose(cell.X * 1000L + 500, cell.Y * 1000L + 500, 0, 0, World.CurrentDate.TotalMilliseconds));
        }
    }

    private static Setup House()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(SandboxFixtures.CoupleOnly(SandboxFixtures.Parse()).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.Item1;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var home = world.Buildings.Single();
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        var bed = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Spot is { Floor: 0 } && pieces[i].Id.Contains("bed"));
        var body = world.Npcs.Single(n => n.Name == "Marina");
        return new Setup(world, body, world.Npcs.First(n => n.Id != body.Id), home, home.Position!.Value, BuildingRooms.Of(home, world.ObjectCatalog), bed, pieces[bed].Spot!.Value.Cell);
    }

    [Fact]
    public void A_bed_behind_a_closed_door_is_marked_and_the_same_bed_through_the_open_door_is_not()
    {
        var s = House();
        var mine = s.Rooms.RoomAt(0, s.BedCell)!;
        var elsewhere = s.Rooms.Floors[0].Rooms.Where(r => r != mine).SelectMany(r => r.Cells).ToList();
        Assert.NotEmpty(elsewhere);

        s.InnerDoors(Doors.Closed);
        foreach (var cell in elsewhere)
        {
            s.Put(s.Body, cell);
            Assert.True(s.BedOffer().Behind, $"de {cell.X},{cell.Y} há parede até a cama");
        }

        s.InnerDoors(Doors.Open);
        var through = elsewhere.Where(cell => { s.Put(s.Body, cell); return s.BedOffer().Behind is null; }).ToList();
        Assert.NotEmpty(through); // pelo vão da porta aberta
        Assert.True(through.Count < elsewhere.Count, "e só por ele: do resto da casa a parede continua");
    }

    [Fact]
    public void Furniture_on_this_side_stays_within_reach()
    {
        var s = House();
        s.InnerDoors(Doors.Closed);
        var mine = s.Rooms.RoomAt(0, s.BedCell)!;
        foreach (var cell in mine.Cells)
        {
            s.Put(s.Body, cell);
            Assert.Null(s.BedOffer().Behind);
        }
    }

    [Fact]
    public void A_person_across_the_wall_is_not_offered_and_talking_is_refused()
    {
        var s = House();
        var doors = s.Rooms.Floors[0].Doors.Select(d => d.Edge).ToHashSet();
        var (here, there) = (from room in s.Rooms.Floors[0].Rooms
                             from a in room.Cells
                             from d in new[] { new CellCoord(1, 0), new CellCoord(0, 1) }
                             let b = new CellCoord(a.X + d.X, a.Y + d.Y)
                             where s.Rooms.RoomAt(0, b) is { } next && next != room && s.Rooms.Blocked[0].Contains(WallEdge.Between(a, b)) && !doors.Contains(WallEdge.Between(a, b))
                             select (a, b)).First();
        s.InnerDoors(Doors.Closed);
        s.Put(s.Body, here);
        s.Put(s.Other, there);
        Assert.False(s.Sees(s.Other));
        Assert.True(new PlayerService(new AllEvents()).Incarnate(s.World, s.Body.Id, "ana", PossessionMode.Full).IsSuccess);
        var talk = new PlayerService(new AllEvents()).Interact(s.World, "ana", "person", s.Other.Id.Value, "talk");
        Assert.False(talk.IsSuccess);

        s.Put(s.Other, here);
        Assert.True(s.Sees(s.Other));
    }

    [Fact]
    public void From_the_street_the_person_inside_is_only_reached_through_the_open_front_door()
    {
        var s = House();
        var (door, facing) = BuildingLayoutCache.DoorOf(s.Home);
        var step = new CellCoord(door.X + facing.X, door.Y + facing.Y);
        s.Put(s.Body, step);
        s.Put(s.Other, door);
        var front = WallEdge.Between(door, step);
        s.Door(front, Doors.Closed, Doors.Open);
        Assert.False(s.Sees(s.Other));
        s.Door(front, Doors.Open, Doors.Closed);
        Assert.True(s.Sees(s.Other));
    }
}
