using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1434: quem está de favor não é o inquilino da casa que o acolheu, casa em chamas não se vende, e o preço conta só o que está de pé.</summary>
public sealed class FireTenureTests
{
    private const int Day = 24;

    private static (WorldState World, WorldClock Clock, TickContext Ctx) Village(bool tenure = true)
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 40, economyRules: ScenarioRunner.DefaultEconomyRules with { Tenure = tenure ? TenureRules.Default : null });
        world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        clock.Run(world, 2 * Day);
        return (world, clock, new TickContext(world, world.Rng, world.Scheduler, new FireWorlds.Sink()));
    }

    /// <summary>As famílias que moram sozinhas numa casa de verdade, pela ordem do id.</summary>
    private static List<Household> Alone(WorldState world) => world.Households
        .Where(h => !h.IsEmpty && h.Dwelling is { } d && world.HouseholdsIn(d).Count == 1 && world.FindBuilding(d) is { UnderWork: null } b && BuildWorks.IsHouseType(world, b.BuildingTypeId))
        .OrderBy(h => h.Id.Value).ToList();

    [Fact]
    public void Who_is_taken_in_is_not_the_tenant_of_the_host_house()
    {
        var (world, _, ctx) = Village();
        var homes = Alone(world);
        var (guest, host) = (homes[0], homes[^1]); // quem chega de favor tem o id menor
        var title = world.Titles!.HomeOf(host.Dwelling!.Value.Value)!;
        Assert.Equal(host.Id.Value, title.Occupant);
        long rent = title.Rent;

        world.MoveHousehold(guest, host.Dwelling.Value, host.Location);
        world.Ground!.Lodgers.Add(guest.Id.Value);
        Deeds.Daily(world, ctx);
        Assert.Equal((host.Id.Value, rent), (title.Occupant, title.Rent));

        host.Evict(ctx.CurrentTick); // quem acolheu se foi: agora é ela quem mora ali
        Deeds.Daily(world, ctx);
        Assert.Equal(guest.Id.Value, title.Occupant);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Nobody_buys_a_house_on_fire_or_in_ruins(bool tenure, bool burning)
    {
        var (world, _, ctx) = Village(tenure);
        var home = Alone(world)[0];
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        if (tenure) world.Titles!.HomeOf(house.Id.Value)!.Owner = home.Head.Value;
        var other = world.Households.First(h => !h.IsEmpty && h.Id != home.Id && h.City == home.City && world.FindNpc(h.Head) is { IsAlive: true });
        if (other.Dwelling is not null) other.Evict(ctx.CurrentTick);
        var (seller, buyer) = (world.FindNpc(home.Head)!, world.FindNpc(other.Head)!);
        buyer.CreditWallet(new Money(1_000_000));
        var before = (seller.Wallet, buyer.Wallet);

        if (burning) Assert.NotNull(Fires.IgniteBuilding(world, ctx, "cozinha", house, 300));
        else world.Fire!.SetDamage(house.Id.Value, world.FireRules!.RuinPm);
        var refused = PlayerOrders.SellHouse(world, ctx, seller, home, house);
        Assert.False(refused.IsSuccess);
        Assert.Contains("em chamas ou em ruína", refused.Error);
        Assert.Equal(before, (seller.Wallet, buyer.Wallet));
        Assert.Equal(house.Id, home.Dwelling);

        if (burning) return;
        world.Fire!.SetDamage(house.Id.Value, 0); // consertada, vende
        Assert.True(PlayerOrders.SellHouse(world, ctx, seller, home, house).IsSuccess);
        Assert.Equal(house.Id, other.Dwelling);
    }

    [Fact]
    public void The_price_counts_only_what_stands_and_comes_back_with_the_works()
    {
        var (world, clock, ctx) = Village();
        var house = world.FindBuilding(Alone(world)[0].Dwelling!.Value)!;
        long whole = HousePricing.Of(world, house, 1);
        world.Fire!.SetDamage(house.Id.Value, 200);
        Assert.InRange(HousePricing.Of(world, house, 1), whole * 0.79, whole * 0.81);
        world.Fire.SetDamage(house.Id.Value, 0);
        Assert.Equal(whole, HousePricing.Of(world, house, 1));

        Assert.NotNull(Fires.IgniteBuilding(world, ctx, "cozinha", house, 900));
        for (int h = 0; h < Day && world.Fire.Burning; h++) clock.Tick(world);
        var work = world.Ground!.Builds.Single(b => b.Id == house.UnderWork);
        long ruin = HousePricing.Of(world, house, 1);
        Assert.True(ruin < whole / 2, $"a ruína vale {ruin} de {whole}");
        work.HoursLeft /= 2;
        Assert.InRange(HousePricing.Of(world, house, 1), ruin + 1, whole - 1);
        BuildWorks.Finish(world, ctx, work);
        Assert.True(HousePricing.Of(world, house, 1) >= whole * 0.99);
    }
}
