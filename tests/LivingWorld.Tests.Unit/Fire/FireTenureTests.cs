using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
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

    private static (WorldState World, WorldClock Clock, TickContext Ctx) Village(bool tenure = true, bool fires = true)
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 40, economyRules: ScenarioRunner.DefaultEconomyRules with { Tenure = tenure ? TenureRules.Default : null });
        if (fires) world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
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
        Assert.EndsWith(burning ? " a casa está pegando fogo" : " a casa está em ruína", refused.Error);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // sem o fogo no mundo o vento e a batida ainda estragam
    public void Any_damage_to_the_structure_lowers_the_price_until_the_repair(bool fires)
    {
        var (world, _, _) = Village(fires: fires);
        var house = world.FindBuilding(Alone(world)[0].Dwelling!.Value)!;
        long whole = HousePricing.Of(world, house, 1);
        house.TakeDamage(300);
        Assert.InRange(HousePricing.Of(world, house, 1), whole * 0.69, whole * 0.71);
        if (fires)
        {
            world.Fire!.SetDamage(house.Id.Value, 200); // o fogo soma ao que já faltava
            Assert.InRange(HousePricing.Of(world, house, 1), whole * 0.49, whole * 0.51);
            world.Fire.SetDamage(house.Id.Value, 0);
        }
        house.Mend(300);
        Assert.Equal(whole, HousePricing.Of(world, house, 1));
    }

    [Fact]
    public void Without_titles_the_price_the_scenario_gives_falls_with_the_damage_too()
    {
        var (world, _, _) = Village(tenure: false);
        var house = world.FindBuilding(Alone(world)[0].Dwelling!.Value)!;
        var recipe = new BuildingRecipe(new Dictionary<ResourceType, long>(), 1, HousingCapacityProvided: 5)
        { Pricing = new PricingTerms(BaseValue: 10_000, CentralityWeight: 0.5, MinMultiplier: 0.1, MaxMultiplier: 3) };
        long whole = PlayerOrders.ListedPrice(world, house, recipe);
        Assert.True(whole > 1000, $"preço {whole}");
        house.TakeDamage(300);
        Assert.InRange(PlayerOrders.ListedPrice(world, house, recipe), whole * 0.69, whole * 0.71);
        house.Mend(300);
        Assert.Equal(whole, PlayerOrders.ListedPrice(world, house, recipe));
        Assert.Equal(0, PlayerOrders.ListedPrice(world, house, null));
        house.TakeDamage(1000);
        Assert.Equal(1, PlayerOrders.ListedPrice(world, house, recipe)); // no chão ainda tem preço: não vira a conta da carteira
    }

    [Fact]
    public void Without_titles_or_a_listed_price_the_offer_from_the_purse_falls_with_the_damage()
    {
        long Sold(int damage)
        {
            var (world, _, ctx) = Village(tenure: false);
            var home = Alone(world)[0];
            var house = world.FindBuilding(home.Dwelling!.Value)!;
            var other = world.Households.First(h => !h.IsEmpty && h.Id != home.Id && h.City == home.City && world.FindNpc(h.Head) is { IsAlive: true });
            if (other.Dwelling is not null) other.Evict(ctx.CurrentTick);
            world.FindNpc(other.Head)!.CreditWallet(new Money(1_000_000));
            house.TakeDamage(damage);
            var sold = PlayerOrders.SellHouse(world, ctx, world.FindNpc(home.Head)!, home, house);
            Assert.True(sold.IsSuccess, sold.Error);
            return sold.Value;
        }

        long whole = Sold(0);
        Assert.InRange(Sold(300), whole * 0.69, whole * 0.71);
    }

    [Theory]
    [InlineData("fogo")]
    [InlineData("ruína")]
    [InlineData("interditada")]
    public void A_house_nobody_may_buy_is_not_offered_for_sale(string why)
    {
        var (world, _, ctx) = Village();
        var home = Alone(world)[0];
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var me = world.FindNpc(home.Head)!;
        me.MoveTo(home.Location, ctx.CurrentTick);
        bool Offered() => PlayerInteractions.Offers(world, me).Any(o => o.Kind == "house" && o.Verbs.Contains("sell"));
        Assert.True(Offered(), "a casa inteira se oferece");
        Break(world, ctx, house, why);
        Assert.False(Offered());
    }

    [Theory]
    [InlineData("fogo")]
    [InlineData("ruína")]
    [InlineData("interditada")]
    public void The_lender_waits_while_the_pledged_house_is_unfit(string why)
    {
        var (world, _, ctx) = Village();
        var home = Alone(world)[0];
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var title = world.Titles!.HomeOf(house.Id.Value)!;
        title.Owner = home.Head.Value;
        var lender = world.Npcs.First(n => n.IsAlive && Deeds.TieOf(world, n.Id.Value, home).Length == 0 && Deeds.Grown(world, n));
        long debt = HousePricing.Of(world, house, HousePricing.Demand(world, house.City, HousePricing.Tenants(world))) / 2;
        var loan = world.CreditBook.Add(new Loan
        {
            Lender = lender.Id.Value,
            Borrower = home.Head.Value,
            Purpose = LoanPurpose.Founding,
            Principal = debt,
            Balance = debt,
            Installment = 10,
            StartTick = world.CurrentDate.TotalHours,
            House = house.Id.Value,
        });
        Break(world, ctx, house, why);
        Debts.WriteOff(world, ctx, loan, 0, "penhora");
        Assert.Contains(loan, world.Credit!.Loans);
        Assert.Equal((home.Head.Value, house.Id.Value, debt), (title.Owner, loan.House, loan.Balance));

        Mend(world, house); // de pé outra vez: agora sim
        Debts.WriteOff(world, ctx, loan, 0, "penhora");
        Assert.Equal(lender.Id.Value, title.Owner);
        Assert.DoesNotContain(loan, world.Credit.Loans);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, -1)]
    [InlineData(false, 0)] // quem devia morreu: ninguém conserta nem paga, e o prazo anda do mesmo jeito
    [InlineData(false, -1)]
    [InlineData(false, -99)] // e morreu em dia: o credor já podia executar no primeiro mês
    public void The_lender_waits_one_more_term_at_most_for_a_house_nobody_repairs(bool debtorLives, int fromDefault)
    {
        var (world, _, ctx) = Village();
        var home = Alone(world).First(h => h.Members.Count > 1);
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        var title = world.Titles!.HomeOf(house.Id.Value)!;
        var debtor = world.FindNpc(home.Head)!;
        title.Owner = debtor.Id.Value;
        var lender = world.Npcs.First(n => n.IsAlive && Deeds.TieOf(world, n.Id.Value, home).Length == 0 && Deeds.Grown(world, n));
        int months = world.EconomyRules.Credit!.DefaultAfterMissedMonths;
        var loan = world.CreditBook.Add(new Loan
        {
            Lender = lender.Id.Value,
            Borrower = debtor.Id.Value,
            Purpose = LoanPurpose.Founding,
            Principal = 50_000_000,
            Balance = 50_000_000,
            Installment = 1_000_000,
            StartTick = world.CurrentDate.TotalHours,
            House = house.Id.Value,
            Missed = Math.Max(0, months + fromDefault),
        });
        house.TakeDamage(600);
        world.Ground!.Closed = [house.Id.Value];
        if (!debtorLives)
        {
            title.Owner = home.Members.First(m => m != debtor.Id).Value; // a herança já passou a casa
            debtor.Die(world.CurrentDate);
        }

        int waited = 0;
        var credit = new CreditSystem();
        while (title.Owner != lender.Id.Value && waited < 3 * months) { credit.Tick(world, ctx); waited++; }
        Assert.Equal(fromDefault == 0 ? months : months + 1, waited); // um prazo depois do mês em que ele já podia executar
    }

    private static void Break(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.Buildings.Building house, string why)
    {
        if (why == "fogo") Assert.NotNull(Fires.IgniteBuilding(world, ctx, "cozinha", house, 300));
        else if (why == "ruína") world.Fire!.SetDamage(house.Id.Value, world.FireRules!.RuinPm);
        else world.Ground!.Closed = [house.Id.Value];
    }

    private static void Mend(WorldState world, LivingWorld.Domain.Cities.Buildings.Building house)
    {
        world.Fire!.Active.Clear();
        world.Fire.SetDamage(house.Id.Value, 0);
        world.Ground!.Closed = null;
    }

    [Fact]
    public void A_house_closed_by_damage_is_refused_by_its_own_reason()
    {
        var (world, _, ctx) = Village();
        var home = Alone(world)[0];
        var house = world.FindBuilding(home.Dwelling!.Value)!;
        world.Titles!.HomeOf(house.Id.Value)!.Owner = home.Head.Value;
        house.TakeDamage(600);
        world.Ground!.Closed = [house.Id.Value];
        var refused = PlayerOrders.SellHouse(world, ctx, world.FindNpc(home.Head)!, home, house);
        Assert.False(refused.IsSuccess);
        Assert.EndsWith(" a casa está interditada até o conserto acabar", refused.Error);
    }

    [Fact]
    public void The_host_still_has_a_house_of_its_own_and_the_guest_does_not()
    {
        var (world, _, _) = Village();
        var homes = Alone(world).Where(h => h.Members.Any(m => Grownup(world, m))).ToList();
        var (guest, host) = (homes[0], homes[^1]); // quem chega de favor tem o id menor
        Assert.False(CanOrderHouse(world, host));
        world.MoveHousehold(guest, host.Dwelling!.Value, host.Location);
        world.Ground!.Lodgers.Add(guest.Id.Value);
        Assert.False(CanOrderHouse(world, host)); // a casa segue sendo de quem acolheu
        Assert.True(CanOrderHouse(world, guest));
    }

    private static bool Grownup(WorldState world, NpcId id) => world.FindNpc(id) is { IsAlive: true } npc && Deeds.Grown(world, npc);

    private static bool CanOrderHouse(WorldState world, Household home) =>
        LifeRequests.ForSelf(world, world.FindNpc(home.Members.First(m => Grownup(world, m)))!).Any(u => u.Id == "house-build");
}
