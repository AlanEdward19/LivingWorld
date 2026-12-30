using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1368: de pé no telhado da própria casa, a despensa e a cama lá embaixo não estão à mão.</summary>
public class PowerRoofReachTests
{
    [Fact]
    public void On_the_roof_of_the_own_house_nothing_inside_it_is_at_hand()
    {
        var a = Of(3, Power("garra", "\"movement.climb:2\""), "garra");
        bool Open(CellCoord c) => PowerMobility.ObstacleM(a.World, c) <= 0 && PlayerGround.Walkable(a.World, c);
        CellCoord West(LivingWorld.Domain.Cities.Buildings.Building b)
        {
            var c = PlayerGround.DoorOf(b)!.Value.Door;
            while (PlayerGround.BuildingIdAt(a.World, c) == b.Id.Value) c = new CellCoord(c.X - 1, c.Y);
            return c;
        }
        var home = a.World.Households.First(h => !h.IsEmpty && h.Id != a.Hero.Household && h.Dwelling is { } d && a.World.FindBuilding(d) is { Position: not null } b && PlayerGround.DoorOf(b) is not null && Open(West(b)));
        var building = a.World.FindBuilding(home.Dwelling!.Value)!;
        double height = PowerMobility.ObstacleM(a.World, PlayerGround.DoorOf(building)!.Value.Door);
        a.World.FindHousehold(a.Hero.Household!.Value)!.RemoveMember(a.Hero.Id);
        a.Hero.LeaveHousehold(a.World.CurrentDate);
        home.AddMember(a.Hero.Id);
        a.Hero.JoinHousehold(home.Id);
        home.Deposit(new ResourceType(a.World.EconomyRules.FoodResourceId), 20);
        Place(a.World, a.Hero, PlayerGround.DoorOf(building)!.Value.Door);
        Assert.Contains(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind == "stock" && o.Verbs.Contains("take"));

        Place(a.World, a.Hero, West(building));
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "garra", null, null, null).IsSuccess);
        a.Fast((int)Math.Ceiling(height / 2 * 1000 / Fine) * Fine + 2 * Fine);
        Assert.True(PowerMobility.OnRoof(a.World, a.Hero));
        Assert.DoesNotContain(PlayerInteractions.Offers(a.World, a.Hero), o => o.Kind is "stock" or "bed" or "door" or "object" or "house");
        Assert.False(a.Service.Interact(a.World, "alan", "stock", home.Id.Value, "take").IsSuccess);
    }

    [Fact]
    public void A_child_below_is_not_picked_up_from_the_air_and_the_one_in_the_arms_goes_up_with_who_flies()
    {
        var a = Of(3, Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\""), "asas", family: ScenarioRunner.DefaultFamilyRules with { SmallChild = SmallChildRules.Default });
        var (world, street) = (a.World, a.Hero.CurrentLocation);
        var child = new Npc(world.NextNpcIdAndAdvance(), "npc", Sex.Male, world.CurrentDate.AddYears(-1), new CultureId(1), street, null, null, household: null, health: 100,
            personality: a.Other.Personality, profession: new ProfessionType(1), currentLocation: street, city: a.Hero.City);
        child.SetBody(0.8, 10, 3);
        child.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        world.AddNpc(child);
        a.Fast(Fine);
        Assert.True(StrandedChildren.Open(world, child, a.Other.Id.Value, world.CurrentDate.TotalHours));
        void Rise(double height)
        {
            var up = a.Service.UsePower(world, "alan", "asas", null, null, null, height);
            Assert.True(up.IsSuccess, up.Error);
            a.Fast(2000);
            Assert.Equal(height, PowerMobility.HeightM(world, a.Hero), 1);
        }
        bool Offered() => PlayerInteractions.Offers(world, a.Hero).Any(o => o.Kind == StrandedChildren.OfferKind && o.Verbs.Contains("carry"));
        bool Carry() => a.Service.Interact(world, "alan", StrandedChildren.OfferKind, child.Id.Value, "carry").IsSuccess;
        Assert.True(Offered());
        Rise(9);
        Assert.False(Offered());
        Assert.False(Carry());
        Assert.Null(child.CarriedBy);

        Rise(0);
        Assert.True(Carry());
        Rise(9);
        Assert.Equal(a.Hero.Id.Value, child.CarriedBy);
        Assert.Equal(9, PowerMobility.HeightM(world, child), 1);
        Place(world, a.Other, a.Hero.CurrentLocation);
        Assert.True(PlayerCombat.MetersBetween(world, a.Other, child) > world.Players.StrikeReachM);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pantry_is_at_hand_from_just_above_it_and_not_from_high_up(bool own)
    {
        var a = Of(3, Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\""), "asas");
        var world = a.World;
        a.Hero.TakeCarried();
        string verb = own ? "take" : "steal";
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        InteractionOffer? Pantry() => PlayerInteractions.Offers(world, a.Hero).FirstOrDefault(o => o.Kind == "stock" && o.Verbs.Contains(verb));
        foreach (var family in world.Households.Where(h => !h.IsEmpty && h.City == a.Hero.City && h.Id == a.Hero.Household == own))
        {
            family.Deposit(food, 50);
            var beside = Enumerable.Range(0, 9).Select(i => new CellCoord(family.Location.X + i % 3 - 1, family.Location.Y + i / 3 - 1))
                .Where(c => world.Map.TryGetCell(c, out _) && PowerMobility.ObstacleM(world, c) <= 0 && PlayerGround.BuildingIdAt(world, c) is null && PlayerGround.Walkable(world, c)).ToList();
            if (beside.Count == 0) continue;
            Place(world, a.Hero, beside[0]);
            if (Pantry() is not null) break;
        }
        a.Fast(Fine);
        long id = Pantry()!.Id;
        void Rise(double height)
        {
            var up = a.Service.UsePower(world, "alan", "asas", null, null, null, height);
            Assert.True(up.IsSuccess, up.Error);
            a.Fast(2000);
            Assert.Equal(height, PowerMobility.HeightM(world, a.Hero), 1);
        }
        long Stock() => world.FindHousehold(new HouseholdId(id))!.Stock[food];
        Rise(1);
        Assert.NotNull(Pantry());
        Rise(9);
        Assert.Null(Pantry());
        long had = Stock();
        var asked = a.Service.Interact(world, "alan", "stock", id, verb, food.Id);
        Assert.False(asked.IsSuccess);
        Assert.Contains("pouse antes", asked.Error);
        Assert.Equal(had, Stock());
        Rise(0);
        Assert.NotNull(Pantry());
        Assert.True(a.Service.Interact(world, "alan", "stock", id, verb, food.Id).IsSuccess);
    }
}
