using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Circulation;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96 com #168 e #170: quem tem um ofício nascido no mundo entra na folha, no salário de cada oficina e na conta de quem procura emprego.</summary>
public sealed class TradeWagesTests
{
    private const int Born = 1_000_001, BornSkill = 1_000_002, Farm = 1;

    /// <summary>Um mundo com salário por oficina e um ofício nascido: na fazenda (ganha o dobro) ou, com <paramref name="activity"/>, sem lugar.</summary>
    private static (WorldState World, Workplace Farm, int From) Create(string? activity = null)
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 40, economyRules: ScenarioRunner.DefaultEconomyRules with { Reactive = ReactiveRules.Default });
        clock.Run(world, 5 * 24);
        world.UseTrades(null, new());
        int from = world.EconomyCatalog.LocationTypeByProfession.Where(p => p.Value == Farm).Min(p => p.Key);
        var trade = new EmergentTrade
        {
            Key = "k",
            ProfessionId = Born,
            SkillId = BornSkill,
            Activity = activity,
            LocationTypeId = activity is null ? Farm : null,
            Wage = activity is null ? world.EconomyRules.WageByProfession[from] * 2 : null
        };
        world.TradesToWrite().Trades.Add(trade);
        world.AddTrade(trade, new(Born, BornSkill), new(BornSkill));
        return (world, world.Workplaces.First(w => w.LocationType.Id == Farm && w.Employees.Count > 2), from);
    }

    private static List<Npc> Hands(WorldState world, Workplace shop) => shop.Employees.Select(id => world.FindNpc(id)!).ToList();

    [Fact]
    public void One_master_does_not_price_the_whole_farm_by_the_master_wage()
    {
        var (world, farm, from) = Create();
        long wage = world.EconomyRules.WageByProfession[from];
        foreach (var npc in Hands(world, farm)) npc.ChangeTrade(new ProfessionType(from), 0);
        int hands = farm.Employees.Count;
        Assert.Equal(hands * wage, CommonFarm.MonthPayroll(world, farm));

        world.FindNpc(farm.Employees[0])!.ChangeTrade(new ProfessionType(Born), 0);
        Assert.InRange(CommonFarm.MonthPayroll(world, farm), (hands + 1) * wage - hands, (hands + 1) * wage + hands); // a média arredonda até uma moeda por pessoa
    }

    [Fact]
    public void The_share_of_the_payroll_knows_the_born_skill()
    {
        var (world, farm, from) = Create();
        var hands = Hands(world, farm);
        foreach (var npc in hands) npc.ChangeTrade(new ProfessionType(from), 0);
        var master = hands[0];
        master.ChangeTrade(new ProfessionType(Born), 0);
        var skills = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        double before = WageMarket.YieldOf(skills, master);
        master.GainSkill(new SkillType(BornSkill), skills.Cap, skills.Cap);
        Assert.True(WageMarket.YieldOf(skills, master) > before * 1.5);

        var manager = new ShopManagementSystem(ScenarioRunner.DefaultSkillsRules);
        manager.Tick(world, new(world, world.Rng, world.Scheduler));
        WageMarket.Reshare(world, skills, world.EconomyRules.Reactive!.Wage!, farm, []);
        double expected = farm.WageShareOf(master.Id);
        manager.Tick(world, new(world, world.Rng, world.Scheduler));
        Assert.Equal(expected, farm.WageShareOf(master.Id), 9);
    }

    [Fact]
    public void A_vacancy_pays_the_born_trade_what_the_shop_pays_today()
    {
        var (world, farm, from) = Create();
        long table = world.EconomyRules.WageByProfession[Born];
        farm.SetWagePm(800);
        Assert.Equal((long)Math.Round(table * 0.8), TradeWork.PaidHere(world, new(Born), farm));
        Assert.Null(TradeWork.PaidHere(world, new(from), farm)); // o ofício de sempre segue pela tabela do lugar
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Who_left_a_trade_without_a_place_counts_as_a_free_hand_of_the_old_one(bool livesFromIt, int more)
    {
        var (world, farm, from) = Create(TradeActivity.Fishing);
        var npc = Hands(world, farm).First(n => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult
            && world.PopulationRules.IsTradeAge(n.AgeYears(world.CurrentDate)));
        npc.ChangeTrade(new ProfessionType(from), 0);
        int before = ShopManagementSystem.IdleByCityAndType(world).GetValueOrDefault((farm.City, Farm));
        farm.Fire(npc.Id);
        npc.Fire();
        npc.ChangeTrade(new ProfessionType(Born), 0);
        if (livesFromIt) world.TradesToWrite().Practice(npc.Id.Value, EmergentTrade.ActivityKey(TradeActivity.Fishing)).Months = 12;
        Assert.Equal(before + more, ShopManagementSystem.IdleByCityAndType(world).GetValueOrDefault((farm.City, Farm)));
    }
}
