using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1123: quem é sequestrado fica num cômodo da casa de quem sequestrou, com o corpo no piso dele, e nunca do lado de fora.</summary>
public class CaptiveRoom1123Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static (Run Run, Npc Victim, Npc Captor) Scene(bool rooms = true)
    {
        var run = Couple(body: false, 7, 275, rooms ? null : root => root.Remove("Rooms"));
        var world = run.World;
        world.UseCrime(CrimeRules.Default with
        {
            Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0, MaxHoldDays = 60 },
            Justice = new JusticeRules { WitnessSeeChance = 0, SleepingSeeChance = 0 },
        });
        return (run, run.Marina, world.Npcs.Single(n => n.Name == "Dona Lúcia"));
    }

    private static void Taken(WorldState world, Npc victim, Npc captor) => Kidnapping.Abduct(world, Ctx(world), captor, victim, "posse", 0, world.Rng.OneShot("k"));

    /// <summary>O corpo está no piso de um cômodo da casa de quem sequestrou, e a célula dele é a mesma em toda pergunta.</summary>
    private static void InTheRoom(WorldState world, Npc victim, Npc captor, bool rooms)
    {
        var house = BuildingCraft.HomeOf(world, world.FindHousehold(captor.Household!.Value))!;
        var inside = victim.Interior;
        Assert.True(inside is not null, $"a vítima não está dentro de prédio nenhum: {victim.CurrentAction} em {victim.CurrentLocation}, cativeiro {world.Crime!.CaptivityOf(victim.Id.Value)?.HoldX},{world.Crime.CaptivityOf(victim.Id.Value)?.HoldY}, {world.CurrentDate.TotalMilliseconds / 3600000.0:0.00} h, casa {house.Position}");
        Assert.Equal((house.Id, 0), (inside!.Building, inside.Floor.Value));
        Assert.True(BuildingLayoutCache.Of(house).IsWalkable(0, inside.LocalCell));
        Assert.Equal(victim.CurrentLocation, PlayerGround.PoseOf(world, victim));
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(world, victim));
        var plan = BuildingRooms.Of(house, world.ObjectCatalog);
        Assert.Equal(rooms, plan.Floors[0].Rooms.Count > 1);
        var room = plan.RoomAt(0, inside.LocalCell);
        Assert.NotNull(room);
        var door = PlayerGround.DoorOf(house)!.Value.Door;
        var entry = plan.RoomAt(0, new CellCoord(door.X - house.Position!.Value.X, door.Y - house.Position.Value.Y));
        if (rooms) Assert.NotSame(entry, room); // não na sala da porta da rua
        Assert.NotEqual(door, victim.CurrentLocation);
        Assert.DoesNotContain(inside.LocalCell, HomeFurniture.CellsOf(HomeFurniture.Of(house, world.ObjectCatalog!), world.ObjectCatalog!, 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_captive_stays_on_the_floor_of_a_room_of_the_captor_s_house(bool rooms)
    {
        var (run, victim, captor) = Scene(rooms);
        Taken(run.World, victim, captor);
        InTheRoom(run.World, victim, captor, rooms);
        var cell = victim.CurrentLocation;
        for (int hour = 0; hour < 30; hour++)
        {
            run.Clock.Run(run.World, 1);
            Assert.True(run.World.IsHeld(victim.Id));
            InTheRoom(run.World, victim, captor, rooms);
            Assert.Equal(cell, victim.CurrentLocation);
        }
    }

    /// <summary>O cativeiro gravado antes, na célula da casa ou do lado de fora e sem cômodo: abre com o mesmo hash e ganha o cômodo na hora seguinte.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_old_captivity_reopens_the_same_and_moves_into_the_room(bool street)
    {
        var (run, victim, captor) = Scene();
        var world = run.World;
        Taken(world, victim, captor);
        var home = world.FindHousehold(captor.Household!.Value)!;
        var old = street ? PlayerGround.DoorOf(BuildingCraft.HomeOf(world, home)!)!.Value.Doorstep : home.Location;
        var held = world.Crime!.CaptivityOf(victim.Id.Value)!;
        (held.HoldX, held.HoldY) = (old.X, old.Y);
        Kidnapping.Put(victim, old, world.CurrentDate.TotalHours);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Crime));

        string saved = WorldSnapshot.Serialize(world);
        var reopened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        run.Clock.Run(reopened, 1);
        var again = reopened.FindNpc(victim.Id)!;
        Assert.NotNull(again.Interior);
        Assert.Equal(again.CurrentLocation, PlayerGround.PoseOf(reopened, again));
        Assert.Equal(BuildingCraft.HomeOf(reopened, reopened.FindHousehold(captor.Household!.Value))!.Id.Value, PlayerGround.InsideBuilding(reopened, again));
    }

    /// <summary>#164: quem procura a pé bate à porta da casa, e não na célula do cômodo: na casa certa acha; noutra, não.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_relative_who_searches_on_foot_finds_the_captive_in_the_room(bool rightHouse)
    {
        var (run, victim, captor) = Scene();
        var world = run.World;
        world.UseCrime(world.CrimeRules! with { Journey = new JourneyRules { SpotChance = 1 } });
        Taken(world, victim, captor);
        var held = world.Crime!.CaptivityOf(victim.Id.Value)!;
        var home = world.FindHousehold(captor.Household!.Value)!;
        Assert.NotEqual(home.Location, new CellCoord(held.HoldX, held.HoldY)); // o cômodo não é a célula da casa: era o que escondia a vítima
        var house = rightHouse ? home : world.Households.First(h => !h.IsEmpty && h.Id != home.Id && h.Id != run.Rafael.Household && h.Location != home.Location);
        var errand = new Errand
        {
            Npc = run.Rafael.Id.Value,
            Kind = ErrandKind.Search,
            Captive = victim.Id.Value,
            TargetId = house.Id.Value,
            ToX = house.Location.X,
            ToY = house.Location.Y,
            There = true,
        };
        world.Crime.PutErrand(errand);
        SearchTrip.Step(world, Ctx(world), run.Rafael, errand, world.Rng.OneShot("busca"));
        Assert.Equal(!rightHouse, world.IsHeld(victim.Id));
    }

    [Fact]
    public void Who_is_freed_leaves_the_room()
    {
        var (run, victim, captor) = Scene();
        var world = run.World;
        Taken(world, victim, captor);
        captor.Die(world.CurrentDate);
        Kidnapping.Daily(world, Ctx(world), 1);
        Assert.False(world.IsHeld(victim.Id));
        Assert.NotEqual(captor.Household, victim.Household);
        Assert.Equal(world.FindHousehold(victim.Household!.Value)!.Location, victim.CurrentLocation);
        Assert.Null(victim.Interior);
    }
}
