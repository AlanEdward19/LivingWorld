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

    /// <summary>A de casa e a dos outros: voando por cima da casa, o motor aceitava pegar e furtar de lá.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Flying_over_a_house_its_pantry_is_neither_offered_nor_given(bool own)
    {
        var a = Of(3, Power("asas", "\"movement.flight:20\", \"movement.ascend:30:10\""), "asas");
        var world = a.World;
        a.Hero.TakeCarried();
        string verb = own ? "take" : "steal";
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var family = world.Households.First(h => !h.IsEmpty && h.City == a.Hero.City && h.Id == a.Hero.Household == own);
        family.Deposit(food, 50);
        bool Offered() => PlayerInteractions.Offers(world, a.Hero).Any(o => o.Kind == "stock" && o.Id == family.Id.Value && o.Verbs.Contains(verb));
        Result<InteractionResult> Ask() => a.Service.Interact(world, "alan", "stock", family.Id.Value, verb, food.Id);

        a.Fast(Fine);
        var up = a.Service.UsePower(world, "alan", "asas", null, null, null, 12);
        Assert.True(up is { IsSuccess: true, Value.Applied: true }, up.Error ?? up.Value?.Reason);
        a.Fast(3000);
        var start = PlayerGround.PoseOf(world, a.Hero);
        Place(world, a.Hero, family.Location); // voou até lá
        Assert.Equal(12, PowerMobility.HeightM(world, a.Hero), 1);
        Assert.False(Offered());
        long had = family.Stock[food];
        var asked = Ask();
        Assert.False(asked.IsSuccess);
        Assert.Contains("pouse antes", asked.Error);
        Assert.Equal(had, family.Stock[food]);

        Place(world, a.Hero, start); // e de volta à rua, onde pode pousar
        Assert.True(a.Service.UsePower(world, "alan", "asas", null, null, null, 0).IsSuccess);
        for (int i = 0; i < 100 && PowerMobility.AirOf(world, a.Hero) is not null; i++) a.Fast(200);
        Place(world, a.Hero, family.Location); // entrou
        Assert.True(Offered());
        Assert.True(Ask().IsSuccess);
    }
}
