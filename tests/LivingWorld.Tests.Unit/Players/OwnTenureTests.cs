using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using AllEvents = LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1187, #955 sobre a posse (#171) e o salário (#170): casa, aluguel, terra, oficina e dívida de quem um jogador conduz só mudam por ordem dele.</summary>
public sealed class OwnTenureTests
{
    private sealed record Scene(WorldState World, WorldClock Clock, AllEvents Sink, TickContext Ctx, HomeTitle Title, Building House, Household Home, Npc Me);

    /// <summary>A vila com posse, dois dias andados; o jogador conduz o dono de uma casa em que ele mora (o personagem próprio, ou um corpo possuído).</summary>
    private static Scene Village(bool own = true)
    {
        var (w, made) = ScenarioRunner.Create(5, initialPopulation: 40, economyRules: ScenarioRunner.DefaultEconomyRules with { Tenure = TenureRules.Default });
        var sink = new AllEvents();
        var clock = new WorldClock(made.Systems, made.MaxIterationsPerTick, sink);
        clock.Run(w, 48);
        foreach (var t in w.Titles!.Homes)
            if (t.Owner >= 0 && w.FindNpc(new NpcId(t.Owner)) is { IsAlive: true, Household: { } h } me && w.FindHousehold(h) is { } home && home.Dwelling?.Value == t.Building
                && w.LifeStageRules.LifeStageOf(me.AgeYears(w.CurrentDate)) is not LivingWorld.Domain.Population.Body.LifeStage.Child)
            {
                Assert.True(new PlayerService(sink).Incarnate(w, me.Id, "alan").IsSuccess);
                if (own) me.MarkPlayerCharacter("alan");
                return new(w, clock, sink, new TickContext(w, w.Rng, w.Scheduler, sink), t, w.FindBuilding(new BuildingId(t.Building))!, home, me);
            }
        throw new InvalidOperationException("a vila não tem dono que more na própria casa");
    }

    private static Npc Stranger(Scene s) => s.World.Npcs.First(n => n.IsAlive && n.Spouse is null && n.AgeYears(s.World.CurrentDate) >= 20 && Deeds.TieOf(s.World, n.Id.Value, s.Home).Length == 0);

    /// <summary>Uma casa vazia de outra pessoa, igual à dele.</summary>
    private static Building Empty(Scene s, long owner)
    {
        var b = new Building(s.World.NextBuildingIdAndAdvance(), s.House.City, s.House.BuildingTypeId, s.World.CurrentDate.TotalHours, s.House.Position, s.House.Orientation, shape: new BuildingShape(6, 5, 1));
        s.World.AddBuilding(b);
        s.World.TitleBook.Add(new HomeTitle { Building = b.Id.Value, City = b.City.Value, Owner = owner });
        return b;
    }

    private static LifeOfferView[] Open(Scene s, string kind) => LifeOffers.For(s.World, s.Me).Where(o => o.Kind == kind).ToArray();

    private static LivingWorld.Domain.Shared.Result<InteractionResult> Say(Scene s, long id, string verb) =>
        PlayerInteractions.Interact(s.World, s.Ctx, s.Me, LifeOffers.Kind, id, verb);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_signs_a_rent_or_buys_a_house_for_the_player_until_he_says_yes(bool own)
    {
        var s = Village(own);
        var landlord = Stranger(s);
        s.Me.CreditWallet(new Money(50_000));
        long purse = s.Me.Wallet.Amount;
        var house = Empty(s, landlord.Id.Value);
        Assert.Null(HouseMarket.OfferFor(s.World, s.Home, house, 1)); // sem ordem, nem compra nem aluguel
        var deal = HouseMarket.OfferFor(s.World, s.Home, house, 1, s.Me)!.Value;
        Assert.Equal("venda", deal.Kind);
        LifeOfferActs.AskHouse(s.World, s.Me, house, deal);
        var asked = Assert.Single(Open(s, LifeOfferActs.House));
        Assert.Contains($"{deal.Price}", asked.Change, StringComparison.Ordinal);
        Assert.Equal(purse, s.Me.Wallet.Amount);
        Assert.Equal(landlord.Id.Value, s.World.Titles!.HomeOf(house.Id.Value)!.Owner);
        if (!own) return;
        long due = BuildWorksDeal(s, house);
        var said = Say(s, asked.Id, "accept");
        if (due > deal.Price) { Assert.False(said.IsSuccess); return; } // o preço subiu: não paga mais que o combinado
        Assert.True(said.IsSuccess, said.Error);
        Assert.Equal(s.Me.Id.Value, s.World.Titles.HomeOf(house.Id.Value)!.Owner);
        Assert.Equal(purse - due, s.Me.Wallet.Amount);
        Assert.Equal(house.Id, s.Home.Dwelling);
    }

    private static long BuildWorksDeal(Scene s, Building house) => LivingWorld.Simulation.Cities.Works.BuildWorks.DealFor(s.World, s.Home, house, s.Me)!.Value.Price;

    [Fact]
    public void An_eviction_asks_first_and_at_the_end_only_gives_a_roof_that_costs_nothing()
    {
        var s = Village();
        var landlord = Stranger(s);
        s.Me.CreditWallet(new Money(50_000));
        Deeds.Transfer(s.World, s.Ctx, s.Title, landlord.Id.Value, "penhora", 0);
        s.Title.Rent = 0;
        s.Title.Occupant = s.Home.Id.Value; // quem comprou manteve os moradores até o prazo
        var other = Empty(s, landlord.Id.Value);
        long purse = s.Me.Wallet.Amount, now = s.World.CurrentDate.TotalHours;
        s.Title.LeaveBy = now + 5 * 24;
        HouseMarket.Rehouse(s.World, s.Ctx);
        Assert.Equal(s.House.Id, s.Home.Dwelling);
        var asked = Assert.Single(Open(s, LifeOfferActs.House));
        Assert.Contains("têm de sair", asked.Text, StringComparison.Ordinal);
        s.Title.LeaveBy = now + 1; // o prazo acaba sem resposta
        HouseMarket.Rehouse(s.World, s.Ctx);
        Assert.NotEqual(s.House.Id, s.Home.Dwelling);
        Assert.NotEqual(other.Id, s.Home.Dwelling);
        Assert.NotNull(s.Home.Dwelling);
        Assert.Equal(purse, s.Me.Wallet.Amount);
    }

    [Fact]
    public void The_players_purse_and_land_stay_out_of_the_house_and_land_market()
    {
        var s = Village();
        s.Me.CreditWallet(new Money(500_000));
        Empty(s, HomeTitle.Commune);
        long purse = s.Me.Wallet.Amount;
        for (int m = 0; m < 12; m++)
        {
            HouseMarket.Swap(s.World, s.Ctx, m);
            HouseMarket.SellLand(s.World, s.Ctx);
        }
        Assert.Equal(purse, s.Me.Wallet.Amount);
        Assert.Equal(s.House.Id, s.Home.Dwelling);
        Assert.DoesNotContain(s.World.Titles!.Parcels, p => p.Owner == s.Me.Id.Value);
    }

    [Fact]
    public void The_wage_and_the_hands_of_the_players_shop_only_change_by_his_order()
    {
        var s = Village();
        var shop = s.World.Workplaces.First(w => !w.Closed && w.Employees.Count > 0 && s.World.EconomyRules.WageByProfession.Count > 0);
        shop.AssignOwner(s.Me.Id);
        Assert.NotNull(s.World.EconomyRules.Reactive?.Wage);
        shop.SetWagePm(1234);
        shop.SetSlackMonths(99);
        int hands = shop.Employees.Count;
        new ShopManagementSystem(ScenarioRunner.DefaultSkillsRules).Tick(s.World, s.Ctx);
        Assert.Equal(1234, shop.WagePm);
        Assert.Equal(hands, shop.Employees.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Saying_yes_to_a_pledge_that_was_closed_since_tells_him_the_debt_waits(bool repaired)
    {
        var s = Village();
        var debtor = Stranger(s);
        var house = Empty(s, debtor.Id.Value);
        var loan = s.World.CreditBook.Add(new Loan
        {
            Lender = s.Me.Id.Value,
            Borrower = debtor.Id.Value,
            Principal = 500,
            Balance = 500,
            Installment = 10,
            Purpose = LoanPurpose.Founding,
            StartTick = s.World.CurrentDate.TotalHours,
            House = house.Id.Value
        });
        Debts.WriteOff(s.World, s.Ctx, loan, 0, "penhora");
        var asked = Assert.Single(Open(s, LifeOfferActs.Debt));
        s.World.Ground!.Closed = [house.Id.Value]; // o estrago veio depois da pergunta
        var said = Say(s, asked.Id, "accept");
        Assert.True(said.IsSuccess, said.Error);
        Assert.Contains("a pergunta volta quando a casa estiver de pé ou quando o prazo acabar", said.Value!.Note, StringComparison.Ordinal);
        Assert.Contains(loan, s.World.Credit!.Loans);
        Assert.Equal(debtor.Id.Value, s.World.Titles!.HomeOf(house.Id.Value)!.Owner);

        Debts.WriteOff(s.World, s.Ctx, loan, 0, "penhora");
        Assert.Empty(Open(s, LifeOfferActs.Debt)); // no mês seguinte, ainda interditada: ninguém pergunta
        if (repaired) s.World.Ground.Closed = null;
        else loan.Missed = 2 * s.World.EconomyRules.Credit!.DefaultAfterMissedMonths;
        Debts.WriteOff(s.World, s.Ctx, loan, 0, "penhora");
        Assert.Single(Open(s, LifeOfferActs.Debt)); // de pé outra vez, ou o prazo acabou: a pergunta volta
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("decline")]
    public void Taking_the_pledge_of_who_does_not_pay_the_player_is_his_choice(string answer)
    {
        var s = Village();
        var debtor = Stranger(s);
        var house = Empty(s, debtor.Id.Value);
        long price = HousePricing.Of(s.World, house, HousePricing.Demand(s.World, house.City, HousePricing.Tenants(s.World)));
        s.Me.CreditWallet(new Money(price));
        var loan = s.World.CreditBook.Add(new Loan
        {
            Lender = s.Me.Id.Value,
            Borrower = debtor.Id.Value,
            Principal = price / 2,
            Balance = price / 2,
            Installment = 10,
            Purpose = LoanPurpose.Founding,
            StartTick = s.World.CurrentDate.TotalHours,
            House = house.Id.Value,
        });
        long purse = s.Me.Wallet.Amount;
        Debts.WriteOff(s.World, s.Ctx, loan, 0, "penhora");
        Assert.Contains(loan, s.World.Credit!.Loans); // a dívida espera a resposta
        Assert.Equal(purse, s.Me.Wallet.Amount);
        var asked = Assert.Single(Open(s, LifeOfferActs.Debt));
        Assert.Contains("devolve até", asked.Change, StringComparison.Ordinal);
        var said = Say(s, asked.Id, answer);
        Assert.True(said.IsSuccess, said.Error);
        Assert.DoesNotContain(loan, s.World.Credit.Loans);
        Assert.Equal(answer == "accept" ? s.Me.Id.Value : debtor.Id.Value, s.World.Titles!.HomeOf(house.Id.Value)!.Owner);
        Assert.Equal(answer == "accept" ? purse - (price - price / 2) : purse, s.Me.Wallet.Amount);
    }
}
