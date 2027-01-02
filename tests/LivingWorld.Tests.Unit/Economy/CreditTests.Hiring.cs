using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#903: a oficina de dono só contrata se o caixa paga alguns meses da folha nova.</summary>
public sealed partial class CreditTests
{
    private static readonly CreditRules HireOnSight = CreditRules.Default;
    private static readonly CreditRules ThreeMonths = CreditRules.Default with { HiringPayrollMonths = 3 };

    /// <summary>A forja do dono e um ferreiro sem trabalho; o caixa paga <paramref name="months"/> meses da folha já com ele.</summary>
    private static (Village V, Workplace Shop, Npc Owner, Npc Seeker) ShopAndSeeker(double months, CreditRules? credit = null, bool ownerWorks = true)
    {
        var v = Make(credit: credit);
        foreach (var w in v.World.Workplaces.Where(w => w.LocationType.Id == Forge)) w.SetClosed(true); // só a dele chama
        var owner = Smith(v, Person(v.World, "dono", 35), 50_000);
        var shop = Found(v, owner)!;
        if (!ownerWorks) // o dono lavra: a forja está vazia e a encomenda da vila pede um ferreiro
        {
            var farm = v.World.Workplaces.First(w => w.LocationType.Id == 1);
            shop.Fire(owner.Id);
            farm.Hire(owner.Id);
            owner.Hire(farm.Id);
        }
        var seeker = Person(v.World, "ferreiro", 25);
        long payroll = Payroll.Due(v.World, shop).Sum(d => d.Wage.Amount) + v.World.EconomyRules.WageByProfession[seeker.Profession.Id];
        shop.TryDebitTreasury(shop.Treasury);
        shop.CreditTreasury(new Money((long)(months * payroll)));
        return (v, shop, owner, seeker);
    }

    [Theory]
    [InlineData(2.9, false)]
    [InlineData(3.0, true)]
    public void A_shop_takes_another_hand_only_when_its_cash_pays_three_months_of_the_new_payroll(double months, bool takes)
    {
        var (v, shop, _, seeker) = ShopAndSeeker(months, ownerWorks: false);
        Assert.True(Payroll.CanPay(v.World, shop, seeker.Profession)); // o critério de antes o contrataria nos dois casos

        new EmploymentSystem().Tick(v.World, v.Ctx);

        Assert.Equal(takes ? 1 : 0, shop.Employees.Count);
    }

    [Fact]
    public void The_owner_always_enters_his_own_shop_and_the_city_shop_does_not_look_at_its_cash()
    {
        var (v, shop, owner, seeker) = ShopAndSeeker(0);
        Assert.True(Payroll.CanTakeOn(v.World, shop, owner.Profession, owner));

        var farm = v.World.Workplaces.First(w => w.LocationType.Id == 1 && w.Owner is null);
        farm.TryDebitTreasury(farm.Treasury);
        Assert.True(Payroll.CanTakeOn(v.World, farm, new ProfessionType(1), seeker));
    }

    /// <summary>Quem largou a forja por uma obra não é mão nova: com caixa para dois meses retoma a vaga; só a folha que falhou o deixa de fora.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Who_comes_back_from_a_building_work_takes_the_kept_place_without_the_three_months(bool payrollFailed, bool returns)
    {
        var (v, shop, _, smith) = ShopAndSeeker(2);
        Assert.False(Payroll.CanTakeOn(v.World, shop, smith.Profession, smith)); // uma mão nova não entraria
        if (payrollFailed) shop.SetPayrollFailed(true);
        v.World.Ground!.OnLeave.Add([smith.Id.Value, shop.Id.Value]);

        LivingWorld.Simulation.Cities.Works.BuildWorks.Tick(v.World, v.Ctx);

        Assert.Equal(returns, smith.Employer == shop.Id);
        Assert.Equal(returns, shop.Employees.Contains(smith.Id));
        Assert.Empty(v.World.Ground!.OnLeave);
    }

    /// <summary>#96: quem virou pedreiro durante a licença volta à forja como ferreiro: o ofício sem lugar próprio não fica com quem tem emprego.</summary>
    [Fact]
    public void Who_became_a_builder_during_the_leave_comes_back_with_the_trade_of_the_place()
    {
        var (v, shop, _, smith) = ShopAndSeeker(2);
        var builder = new LivingWorld.Domain.Population.Trades.EmergentTrade
        {
            Key = LivingWorld.Domain.Population.Trades.EmergentTrade.ActivityKey(LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork),
            Activity = LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork,
            ProfessionId = 7001,
            SkillId = 7002,
            City = smith.City,
        };
        v.World.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
        v.World.TradesToWrite().Trades.Add(builder);
        var forge = smith.Profession;
        smith.ChangeTrade(new ProfessionType(builder.ProfessionId), 0);
        v.World.Ground!.OnLeave.Add([smith.Id.Value, shop.Id.Value]);

        LivingWorld.Simulation.Cities.Works.BuildWorks.Tick(v.World, v.Ctx);

        Assert.Equal(shop.Id, smith.Employer);
        Assert.Equal(forge, smith.Profession);
    }

    /// <summary>Quem foi preso durante a licença não consta na oficina enquanto está na cela; solto, volta ao lugar.</summary>
    [Fact]
    public void Who_is_held_during_the_leave_only_comes_back_once_free()
    {
        var (v, shop, _, smith) = ShopAndSeeker(2);
        v.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var captivity = new LivingWorld.Simulation.Crime.Captivity { Victim = smith.Id.Value, Offender = -1 };
        v.World.Crime!.AddCaptivity(captivity);
        v.World.Ground!.OnLeave.Add([smith.Id.Value, shop.Id.Value]);

        LivingWorld.Simulation.Cities.Works.BuildWorks.Tick(v.World, v.Ctx);
        Assert.Null(smith.Employer);

        v.World.Crime.RemoveCaptivity(captivity);
        LivingWorld.Simulation.Cities.Works.BuildWorks.Tick(v.World, v.Ctx);
        Assert.Equal(shop.Id, smith.Employer);
    }

    /// <summary>A oficina que acaba de abrir ainda não vendeu nada: o capital de giro da abertura já paga a primeira pessoa além do dono.</summary>
    [Fact]
    public void A_shop_that_just_opened_can_take_its_first_hand_before_selling_anything()
    {
        var v = Make();
        var owner = Smith(v, Person(v.World, "dono", 35), 50_000);
        var shop = Found(v, owner)!;
        var first = Person(v.World, "primeiro", 25);

        Assert.Equal(owner.Id, Assert.Single(shop.Employees));
        Assert.True(Payroll.CanTakeOn(v.World, shop, first.Profession, first), $"caixa {shop.Treasury.Amount}");
    }

    /// <summary>Na vila recém-fundada os locais são da cidade, que cobre a folha: com a regra o primeiro dia emprega a mesma gente.</summary>
    [Fact]
    public void A_village_just_founded_employs_the_same_people_on_its_first_day()
    {
        Assert.Equal(EmployedAfterADay(HireOnSight), EmployedAfterADay(ThreeMonths));
        Assert.True(EmployedAfterADay(ThreeMonths) > 0);
    }

    private static int EmployedAfterADay(CreditRules credit)
    {
        var (world, clock) = ScenarioRunner.Create(7, economyRules: ScenarioRunner.DefaultEconomyRules with { Credit = credit });
        clock.Run(world, 24);
        return world.Npcs.Count(n => n.IsAlive && n.Employer is not null);
    }

    /// <summary>Um ano de uma forja que vende menos do que a folha de dois: sem a regra ela contrata e demite; com ela, não.</summary>
    [Fact]
    public void A_shop_that_sells_less_than_two_wages_does_not_hire_and_dismiss_month_after_month()
    {
        int with = YearOfThinSales(ThreeMonths), without = YearOfThinSales(HireOnSight);

        Assert.Equal(0, with);
        Assert.True(without >= 3, $"sem a regra: {without}"); // é o ciclo da issue
    }

    private static int YearOfThinSales(CreditRules credit)
    {
        var (v, shop, owner, seeker) = ShopAndSeeker(1, credit);
        owner.TryDebitWallet(owner.Wallet);
        var due = Payroll.Due(v.World, shop).Sum(d => d.Wage.Amount);
        for (int month = 0; month < 12; month++)
        {
            if (seeker.Employer is null && Payroll.CanTakeOn(v.World, shop, seeker.Profession, seeker) && shop.Hire(seeker.Id).IsSuccess) seeker.Hire(shop.Id);
            shop.TryDebitTreasury(shop.Treasury);
            shop.CreditTreasury(new Money(due + 10)); // a venda do mês paga o dono e quase nada mais
            long before = Coin(v.World);
            new WorkingCapitalSystem(ScenarioRunner.DefaultSkillsRules).Tick(v.World, v.Ctx);
            Assert.Equal(before, Coin(v.World));
            owner.TryDebitWallet(owner.Wallet);
        }
        return v.Log.All.Count(e => e.Kind == WorldEventKind.Fired && e.SourceSystem == WorkingCapitalSystem.SystemName);
    }

    [Fact]
    public void A_world_saved_before_the_rule_keeps_hiring_as_it_did_and_writes_nothing_new()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(HireOnSight);
        Assert.DoesNotContain(nameof(CreditRules.HiringPayrollMonths), json);
        Assert.Equal(0, System.Text.Json.JsonSerializer.Deserialize<CreditRules>(json)!.HiringPayrollMonths);
    }
}
