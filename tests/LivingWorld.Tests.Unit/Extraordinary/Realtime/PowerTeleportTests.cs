using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Objects;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#722: quem é teleportado, ou passa por um portal, chega inteiro ao destino: fora do cômodo, do telhado, do salto e da viagem em que estava.</summary>
public class PowerTeleportTests
{
    private const string Cast = "\"Cast\": { \"EffectId\": \"risco\", \"DurationMs\": 400 }";
    private static readonly string Bolt = Power("tiro", "\"combat.projectile:fogo:24:40:20\"", extra: Cast);
    private static readonly string Grip = Power("garra", "\"movement.climb:2\"");
    private static readonly string Spring = Power("mola", "\"movement.leap:60:30\"");

    /// <summary>De pé no chão aberto do destino, para o alcance, a linha do disparo e o desenho.</summary>
    private static void Stands(PowerArena a, Npc npc, CellCoord at)
    {
        Assert.Null(npc.Interior);
        Assert.Null(PlayerGround.InsideBuilding(a.World, npc));
        Assert.Null(PowerMobility.AirOf(a.World, npc));
        Assert.Equal(0, PowerMobility.HeightM(a.World, npc));
        Assert.Equal(at, npc.CurrentLocation);
        Assert.Equal(at, PlayerGround.PoseOf(a.World, npc));
        Assert.Equal((at.X + 0.5, at.Y + 0.5), PlayerCombat.Where(a.World, npc));
    }

    private static Building House(PowerArena a, int floors = 1) =>
        a.World.Buildings.Where(b => b.Position is not null && b.CompletedAtTick <= a.World.CurrentDate.TotalHours && BuildingLayoutCache.Of(b).Layout.Floors >= floors)
            .OrderBy(b => b.Id.Value).First();

    /// <summary>Uma célula de chão aberto, sem ninguém, longe de todos.</summary>
    private static CellCoord Open(PowerArena a) =>
        (from y in Enumerable.Range(1, a.World.Map.Height - 2) from x in Enumerable.Range(1, a.World.Map.Width - 2) select new CellCoord(x, y))
        .First(c => TeleportMechanic.DestinationError(a.World, c) is null && PlayerGround.PersonAt(a.World, a.Hero, c) is null && c != a.Hero.CurrentLocation);

    [Fact]
    public void An_npc_teleported_out_of_a_room_is_hit_in_the_street()
    {
        var a = Of(3, Bolt, "tiro", player: false, objects: ObjectCatalogTests.SampleCatalog());
        var street = PlayerGround.PoseOf(a.World, a.Other);
        var house = House(a);
        a.Other.EnterBuilding(house.Id, new FloorLevel(0), BuildingRooms.Of(house, a.World.ObjectCatalog).Floors[0].Rooms[0].Cells[0]);
        TeleportMechanic.Move(a.World, a.Ctx, a.Other, street);
        Stands(a, a.Other, street);
        a.Fast(0);
        a.Other.SetHealth(100);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "tiro", a.Other.Id, null).Value!.Applied);
        a.Fast(1000);
        Assert.True(a.Other.Health < 100);
    }

    /// <summary>O corpo do jogador no térreo não tem <c>Interior</c>: está na casa só pela célula; no andar de cima, tem.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_player_teleported_out_of_a_house_stands_in_the_street_and_walks_on(int floor)
    {
        var a = Of(3, Bolt, "tiro", objects: ObjectCatalogTests.SampleCatalog());
        var house = House(a, floor + 1);
        var door = PlayerGround.DoorOf(house)!.Value.Door;
        Place(a.World, a.Hero, door);
        if (floor > 0) a.Hero.EnterBuilding(house.Id, new FloorLevel(floor), BuildingRooms.Of(house, a.World.ObjectCatalog).Floors[floor].Rooms[0].Cells[0]);
        a.Hero.SetFine(PlayerWalk.FineOf(a.World, a.Hero, a.World.CurrentDate.TotalMilliseconds) with { HeadingX = 1000 }); // andava pela casa
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(a.World, a.Hero));
        var street = Open(a);
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, street);
        Stands(a, a.Hero, street);
        a.Fast(Fine);
        Assert.Equal(street, PlayerGround.PoseOf(a.World, a.Hero)); // não volta para a casa no passo seguinte
        Assert.True(a.Service.Walk(a.World, "alan", 0, 0).IsSuccess);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_goes_through_a_portal_leaves_the_room(bool player)
    {
        var a = Of(3, Bolt, "tiro", player: player, objects: ObjectCatalogTests.SampleCatalog());
        var house = House(a, 2);
        var from = house.Position!.Value;
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.CurrentLocation == from).ToList()) Place(a.World, npc, new CellCoord(1, 1));
        var street = Open(a);
        Place(a.World, a.Hero, from);
        a.Hero.EnterBuilding(house.Id, new FloorLevel(1), BuildingRooms.Of(house, a.World.ObjectCatalog).Floors[1].Rooms[0].Cells[0]);
        a.World.UpsertExtraordinaryCarrier(a.State with { IsManifested = true, DimensionalPortals = [new DimensionalPortal(from, street, "tiro", 1)] });
        DimensionMechanic.ApplyPortals(a.World, a.Ctx);
        Stands(a, a.Hero, street);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_teleported_from_a_roof_stands_on_the_ground(bool player)
    {
        var a = Of(3, Grip, "garra", player: player);
        var house = House(a);
        PowerClimbTests.OnTheRoofOf(a, house, PowerMobility.HeightM(house));
        var street = Open(a);
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, street);
        Stands(a, a.Hero, street);
        a.Fast(500);
        Stands(a, a.Hero, street);
    }

    [Fact]
    public void Who_is_teleported_in_mid_leap_does_not_land_where_the_leap_was_going()
    {
        var a = Of(3, Spring, "mola", apart: 5);
        var target = new CellCoord(a.Hero.CurrentLocation.X + 4, a.Hero.CurrentLocation.Y);
        Assert.True(a.Service.UsePower(a.World, "alan", "mola", null, target.X, target.Y).Value!.Applied);
        long end = a.State.Runtime!.Air!.EndMs;
        a.Fast((int)(end - a.World.CurrentDate.TotalMilliseconds) / 2 / Fine * Fine);
        Assert.True(PowerMobility.HeightM(a.World, a.Hero) > 1);
        var street = Open(a);
        var small = new Npc(a.World.NextNpcIdAndAdvance(), "Lia", Sex.Female, a.World.CurrentDate.AddYears(-1), a.Hero.Culture, a.Hero.CurrentLocation, null, null, household: null,
            health: 100, personality: a.Hero.Personality, profession: a.Hero.Profession, currentLocation: a.Hero.CurrentLocation, city: a.Hero.City); // #201: no colo dele
        a.World.AddNpc(small);
        a.World.FindHousehold(a.Hero.Household!.Value)!.AddMember(small.Id);
        small.JoinHousehold(a.Hero.Household.Value);
        small.SetCarriedBy(a.Hero.Id.Value);
        a.Hero.SetArms(new LivingWorld.Domain.Population.Family.ArmsLoad([small.Id.Value], 9000));
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, street);
        Assert.Equal((street, a.Hero.Id.Value), (small.CurrentLocation, small.CarriedBy)); // o pouso antes da travessia não a larga
        Stands(a, a.Hero, street);
        a.Fast(3000); // passa a hora do pouso que já estava marcado
        Stands(a, a.Hero, street);
    }

    [Fact]
    public void Who_is_teleported_during_a_flying_trip_is_not_left_on_the_route()
    {
        var (a, _, height) = PowerStopFlightTests.OverAHouse(street: true);
        Assert.True(height > 0);
        var street = Open(a);
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, street);
        Assert.NotEqual(ActionType.Travel, a.Hero.CurrentAction);
        Stands(a, a.Hero, street);
    }
}
