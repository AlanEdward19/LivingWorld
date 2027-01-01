using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1122: quem foi levado não vende, a casa decide a ida à feira pelo que viveu e ouviu, e a feira vazia não conta como comida à venda.</summary>
public class FairMemory1122Tests
{
    private const long Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static Workplace FairOf(WorldState world) => world.Workplaces.Single(w => w.LocationType.Id == 7);

    private static WorldState Saturday(int hour)
    {
        var run = Couple(body: false, 7, 275);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + hour * Hour) run.Host.Cycle(run.Service);
        return run.World;
    }

    private static OutingState Selling(WorldState world) => world.Careers!.Outings!.Single(o => o.Place == FairSellers.Selling);

    private static GroceryStore RuleOf(WorldState world) => Groceries.RulesOf(world)!.Groceries!.Stores!.Single(s => s.LocationType == 7);

    /// <summary>Uma casa sem ninguém que conheça quem vende.</summary>
    private static Household Strangers(WorldState world)
    {
        var seller = new NpcId(Selling(world).Npc);
        var home = world.Households.First(h => !h.IsEmpty && !h.Members.Contains(seller));
        foreach (var member in home.Members) world.RemoveRelationship(new RelationshipKey(member, seller));
        return home;
    }

    [Fact]
    public void A_seller_who_is_held_leaves_the_stall_empty()
    {
        var world = Saturday(8);
        var fair = FairOf(world);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.Single(FairSellers.StallsAt(world, fair, now));
        var seller = new NpcId(Selling(world).Npc);
        world.Crime!.AddCaptivity(new Captivity { Victim = seller.Value, Offender = world.Npcs.First(n => n.Id != seller).Id.Value });
        Assert.True(world.IsHeld(seller));
        Assert.Empty(FairSellers.StallsAt(world, fair, now));
        Assert.False(Groceries.HasStallNow(world, fair));
    }

    [Fact]
    public void Each_wasted_trip_lowers_the_chance_of_going_again()
    {
        var world = Saturday(8);
        var (fair, rule, home) = (FairOf(world), RuleOf(world), Strangers(world));
        int Days(int lost) => Enumerable.Range(0, 400).Count(d => FairSellers.Expects(world, rule, fair, home, new HouseFood { FairEmpty = lost }, d * Day));
        Assert.Equal(400, Days(0)); // quem nunca perdeu a ida conta com a feira
        int once = Days(1), thrice = Days(3);
        Assert.InRange(once, 160, 240);
        Assert.InRange(thrice, 25, 80);
    }

    [Fact]
    public void Who_knows_the_seller_heard_that_the_fair_is_on()
    {
        var world = Saturday(8);
        var (fair, rule, home) = (FairOf(world), RuleOf(world), Strangers(world));
        var key = new RelationshipKey(home.Members.First(), new NpcId(Selling(world).Npc));
        var burnt = new HouseFood { FairEmpty = 12 };
        Assert.DoesNotContain(Enumerable.Range(0, 60), d => FairSellers.Expects(world, rule, fair, home, burnt, d * Day));
        world.GetOrCreateRelationship(key, 0);
        Assert.All(Enumerable.Range(0, 60), d => Assert.True(FairSellers.Expects(world, rule, fair, home, burnt, d * Day)));
    }

    [Fact]
    public void The_house_remembers_an_empty_fair_until_it_finds_a_seller()
    {
        var world = Saturday(8);
        var fair = FairOf(world);
        long now = world.CurrentDate.TotalMilliseconds;
        var selling = Selling(world);
        var customer = world.Npcs.First(n => n.IsAlive && n.Id.Value != selling.Npc);
        var house = new HouseFood();
        world.Careers!.Outings!.Remove(selling);
        Assert.Null(FairSellers.Arrive(world, fair, customer, house, 0, now));
        Assert.Null(FairSellers.Arrive(world, fair, customer, house, 0, now));
        Assert.Equal(2, house.FairEmpty);
        world.Careers.Outings.Add(selling);
        Assert.Equal(selling.Stall, FairSellers.Arrive(world, fair, customer, house, selling.Stall + 1, now)); // a barraca escolhida está vazia: vai à que está aberta
        Assert.Equal(0, house.FairEmpty);
    }

    [Fact]
    public void Who_found_the_fair_empty_does_not_go_back_to_it_the_same_day()
    {
        var world = Saturday(8);
        var (g, fair, home) = (Groceries.RulesOf(world)!.Groceries!, FairOf(world), Strangers(world));
        var buyer = world.FindNpc(home.Members.First())!;
        long now = world.CurrentDate.TotalMilliseconds, today = now / Day + 1;
        bool Listed(HouseFood house) => Groceries.Ranked(world, g, buyer, house, freshOnly: true, 2, now).Contains(fair);
        Assert.True(Listed(new HouseFood { FairDay = today })); // foi hoje e achou quem vende
        Assert.False(Listed(new HouseFood { FairDay = today, FairEmpty = 1 }));
        Assert.True(Listed(new HouseFood { FairDay = today - 7, FairEmpty = 1 })); // a feira perdida foi a da semana passada
    }

    [Fact]
    public void Food_at_a_fair_without_sellers_is_not_for_sale()
    {
        var world = Saturday(8);
        int food = Groceries.RulesOf(world)!.Groceries!.Resource;
        var buyer = world.Npcs.First(n => n.IsAlive && n.City == FairOf(world).City);
        buyer.CreditWallet(new Money(500));
        foreach (var shop in world.Workplaces.Where(w => w.LocationType.Id != 7)) shop.Withdraw(new ResourceType(food), shop.Stock.GetValueOrDefault(new ResourceType(food)));
        Assert.True(Theft.CanBuy(world, buyer, food));
        world.Careers!.Outings!.Clear();
        Assert.False(Theft.CanBuy(world, buyer, food));
    }

    /// <summary>O mundo gravado antes da issue reabre com o mesmo hash, e a lembrança da feira vazia volta inteira do disco.</summary>
    [Fact]
    public void The_memory_of_an_empty_fair_survives_a_save_and_its_absence_keeps_the_old_hash()
    {
        var world = Saturday(8);
        foreach (var h in world.Food!.Houses) h.FairEmpty = 0;
        world.FoodChanged();
        Assert.DoesNotContain("FairEmpty", WorldSnapshot.Serialize(world));
        string before = WorldSnapshot.CanonicalHash(world);
        world.Food.Houses[0].FairEmpty = 2;
        world.FoodChanged();
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(2, reopened.Food!.Houses[0].FairEmpty);
        reopened.Food.Houses[0].FairEmpty = 0;
        Assert.Equal(before, WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void A_doubt_out_of_range_is_refused_with_the_path_of_the_field()
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(s => s!["fair"]).First(f => f is not null)!["sellers"]!.AsObject()["doubt"] = 2;
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("fair.sellers.doubt", loaded.Error);
    }
}
