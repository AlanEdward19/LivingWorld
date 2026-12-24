using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#984: quem sai deste universo de cima de um prédio, na parede ou no ar volta à rua, nunca para dentro da casa; e quem saiu da rua também, se
/// um prédio se ergueu ali enquanto estava fora.</summary>
public class ReturnToTheStreetTests
{
    private static readonly string Able = Power("corpo", "\"movement.climb:2\", \"movement.flight:4\", \"movement.ascend:30:10\"");

    private static (PowerArena A, Building Building, CellCoord Roof) Village(bool player = false)
    {
        var a = Of(3, Able, "corpo", player: player);
        a.World.UseMultiverse(new MultiverseRules());
        var building = PowerMobilityTests.Crossing(a).Building;
        return (a, building, PlayerGround.DoorOf(building)!.Value.Door);
    }

    /// <summary>Em cima da casa: de pé no telhado, ou pairando dois metros acima dele.</summary>
    private static void Over(PowerArena a, Building building, CellCoord roof, string kind)
    {
        Place(a.World, a.Hero, roof);
        long now = a.World.CurrentDate.TotalMilliseconds;
        int cm = (int)Math.Round(PowerMobility.HeightM(building) * 100) + (kind == PowerAir.Flight ? 200 : 0);
        a.World.UpsertExtraordinaryCarrier(a.State with
        {
            Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("corpo", kind, now, now, cm, cm) { ClimbMps = 2, AnchorBuilding = kind == PowerAir.Climb ? building.Id.Value : null } },
        });
        Assert.Null(PlayerGround.InsideBuilding(a.World, a.Hero));
        Assert.Equal(building.Id.Value, PlayerGround.BuildingIdAt(a.World, a.Hero.CurrentLocation));
    }

    /// <summary>Volta por quem chega (<see cref="Crossing.Arrive"/>) ou porque a travessia caiu no meio (<see cref="Crossing.Undo"/>).</summary>
    private static Npc Back(WorldState world, TravelerCapsule capsule, bool undone)
    {
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        return undone ? Crossing.Undo(world, ctx, world.Multiverse!.Absent.Single(x => x.CrossingId == capsule.CrossingId)) : Crossing.Arrive(world, ctx, capsule);
    }

    private static void InTheStreet(WorldState world, Npc back)
    {
        Assert.True(back.IsAlive);
        Assert.Null(PlayerGround.InsideBuilding(world, back));
        Assert.Equal(0, PowerMobility.ObstacleM(world, back.CurrentLocation));
        Assert.Null(PowerMobility.AirOf(world, back));
    }

    /// <summary>A casa ganha um cômodo de uma célula, no térreo.</summary>
    private static void AddRoom(PowerArena a, Building building, CellCoord cell)
    {
        building.Edit ??= new HomeEdit();
        building.Edit.Cells.Add(new CellCoord(cell.X - building.Position!.Value.X, cell.Y - building.Position.Value.Y));
        building.Edit.Touch();
        Building.TouchLayoutVersion();
        Assert.Equal(building.Id.Value, PlayerGround.BuildingIdAt(a.World, cell));
    }

    [Theory]
    [InlineData(PowerAir.Climb, false, false)]
    [InlineData(PowerAir.Climb, true, false)]
    [InlineData(PowerAir.Climb, false, true)]
    [InlineData(PowerAir.Flight, false, false)]
    [InlineData(PowerAir.Flight, true, true)]
    public void Who_left_from_over_a_house_comes_back_to_the_street_beside_it(string kind, bool undone, bool player)
    {
        var (a, building, roof) = Village(player);
        Over(a, building, roof, kind);
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        a.Clock.Run(a.World, 30);
        var back = Back(a.World, capsule, undone);
        InTheStreet(a.World, back);
        Assert.Equal(a.Hero.Id, back.Id);
        Assert.InRange(Math.Max(Math.Abs(back.CurrentLocation.X - roof.X), Math.Abs(back.CurrentLocation.Y - roof.Y)), 1, 12);
        a.Clock.Run(a.World, 2);
    }

    [Fact]
    public void Who_left_in_the_middle_of_a_flight_over_a_house_comes_back_to_the_street()
    {
        var (a, roof, _) = PowerStopFlightTests.OverAHouse(street: false);
        a.World.UseMultiverse(new MultiverseRules());
        Assert.Equal(ActionType.Travel, a.Hero.CurrentAction);
        Assert.True(PowerMobility.ObstacleM(a.World, roof) > 0);
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        InTheStreet(a.World, Back(a.World, capsule, undone: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_house_that_fell_or_grew_meanwhile_does_not_hold_who_comes_back(bool grew)
    {
        var (a, building, roof) = Village();
        Over(a, building, roof, PowerAir.Climb);
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        var street = a.Hero.CurrentLocation;
        a.Clock.Run(a.World, 3);
        if (grew)
        {
            AddRoom(a, building, street);
        }
        else a.World.RemoveBuilding(building);
        var back = Back(a.World, capsule, undone: false);
        InTheStreet(a.World, back);
        Assert.Equal(!grew, back.CurrentLocation == street);
    }

    /// <summary>Também quem não tem poder nenhum.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_house_built_over_the_street_where_one_stood_does_not_swallow_who_comes_back(bool powered)
    {
        var (a, _, _) = Village();
        if (!powered) a.World.RemoveExtraordinaryCarrier(a.Hero.Id);
        var stood = a.Hero.CurrentLocation;
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, stood));
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        Assert.Equal(stood, a.Hero.CurrentLocation); // quem está no chão não se mexe
        a.Clock.Run(a.World, 3);
        a.World.AddBuilding(new Building(a.World.NextBuildingIdAndAdvance(), a.World.Cities[0].Id, 1, a.World.CurrentDate.TotalHours - 1,
            position: new CellCoord(stood.X - 1, stood.Y - 1), orientation: 0, shape: new BuildingShape(4, 4, 1)));
        Assert.NotNull(PlayerGround.BuildingIdAt(a.World, stood));
        InTheStreet(a.World, Back(a.World, capsule, undone: false));
    }

    /// <summary>O objeto que lhe dava o poder gastou em casa enquanto ele estava fora: já não há portador que diga que ele estava no telhado, e nem
    /// assim ele volta para dentro: desceu ao sair.</summary>
    [Fact]
    public void Who_lost_the_power_while_away_still_comes_back_to_the_street()
    {
        var (a, building, roof) = Village();
        Over(a, building, roof, PowerAir.Climb);
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        Assert.Equal(0, PowerMobility.ObstacleM(a.World, a.Hero.CurrentLocation));
        a.Clock.Run(a.World, 3);
        ExtraordinaryStateSystem.Lose(a.World, a.Ctx, a.Hero, "corpo", "artifact:gastou");
        Assert.Null(a.World.CarrierOf(a.Hero.Id));
        InTheStreet(a.World, Back(a.World, capsule, undone: false));
    }

    /// <summary>Quem saiu de dentro de casa, no chão, volta para dentro dela: nada muda para ele.</summary>
    [Fact]
    public void Who_left_from_inside_the_house_comes_back_inside()
    {
        var (a, building, inside) = Village();
        Place(a.World, a.Hero, inside);
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        a.Clock.Run(a.World, 3);
        var back = Back(a.World, capsule, undone: false);
        Assert.Equal(inside, back.CurrentLocation);
        Assert.Equal(building.Id.Value, PlayerGround.InsideBuilding(a.World, back));
    }

    /// <summary>O cômodo acrescentado à casa é casa: quem saiu de dentro dele volta para ele, com ou sem poder, andando por si ou posto ali pelo motor,
    /// chegando ou desfeita a travessia, e também do mundo salvo enquanto estava fora.</summary>
    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, false, null)]
    [InlineData(false, true, false, null)]
    [InlineData(false, false, true, null)]
    [InlineData(false, true, true, null)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    public void Who_left_from_a_room_added_to_the_house_comes_back_to_it(bool powered, bool placed, bool undone, bool? positional)
    {
        var (a, building, _) = Village();
        if (!powered) a.World.RemoveExtraordinaryCarrier(a.Hero.Id);
        var at = building.Position!.Value;
        var room = a.World.Map.Cells.Select(c => c.Coord).Where(c => PowerMobility.ObstacleM(a.World, c) == 0)
            .MinBy(c => (Math.Abs(c.X - at.X) + Math.Abs(c.Y - at.Y), c.X, c.Y));
        AddRoom(a, building, room);
        Place(a.World, a.Hero, room);
        if (placed) a.Hero.EnterBuilding(building.Id, new FloorLevel(0), new CellCoord(room.X - at.X, room.Y - at.Y));
        Assert.Equal(building.Id.Value, PlayerGround.InsideBuilding(a.World, a.Hero));

        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        Assert.Null(a.Hero.Interior);
        a.Clock.Run(a.World, 3);
        var world = positional is { } format ? Reopened(a.World, format) : a.World;
        var back = Back(world, capsule, undone);
        Assert.Equal(room, back.CurrentLocation);
        Assert.Equal(building.Id.Value, PlayerGround.InsideBuilding(world, back));
    }

    /// <summary>Só quem saiu de um cômodo acrescentado deixa a marca no estado gravado.</summary>
    [Fact]
    public void Who_left_from_the_street_or_the_house_as_built_leaves_no_new_mark()
    {
        foreach (bool inside in new[] { false, true })
        {
            var (a, _, door) = Village();
            if (inside) Place(a.World, a.Hero, door);
            Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
            Assert.DoesNotContain("InAddedRoom", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
        }
    }

    private static WorldState Reopened(WorldState saved, bool positional)
    {
        var world = positional ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(saved, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(saved));
        Assert.Equal(WorldSnapshot.CanonicalHash(saved), WorldSnapshot.CanonicalHash(world));
        return world;
    }

    /// <summary>O mundo salvo com ele fora reabre com o mesmo hash, nos dois formatos, e o devolve à rua; também o que foi salvo antes de ele descer ao
    /// sair, com o corpo ainda por cima da casa.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_world_saved_with_the_traveler_away_gives_him_back_to_the_street(bool positional, bool before)
    {
        var (a, building, roof) = Village();
        Over(a, building, roof, PowerAir.Climb);
        var air = a.State.Runtime!.Air;
        var capsule = Crossing.Leave(a.World, a.Ctx, a.Hero, 9);
        if (before) // como se gravava: a célula do telhado, e o apoio no portador
        {
            a.Hero.MoveTo(roof, a.World.CurrentDate.TotalHours);
            a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = a.State.Runtime! with { Air = air } });
        }
        var world = Reopened(a.World, positional);
        InTheStreet(world, Back(world, capsule, undone: false));
    }
}
