using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>AD-191, 2ª rodada: a casa com a comida curta vai à banca que tem comida (metrópole seed 2, ano 12: a mais perto vendia só
/// água e as crianças morriam com as outras bancas cheias), e a vontade de ganhar o pão só puxa ao trabalho quem tem onde ganhar
/// (vila seed 39: a órfã de 9 anos "trabalhava" parada em casa e morreu de sede com água na despensa).</summary>
public sealed class HouseholdFoodRoundTwoTests
{
    private static (WorldState World, LivingWorld.Domain.Population.Family.Household Home, Workplace Near, Workplace Far) Village(bool anyStall)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, _) = ScenarioRunner.Create(7, needsRules: needs with { Provisioning = needs.Provisioning with { FoodFromAnyStall = anyStall } });
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var near = world.Workplaces.First(w => w.LocationType.Id == 1);
        near.Withdraw(food, near.Stock.GetValueOrDefault(food)); // a banca mais perto: só água
        near.Deposit(water, 100, world.EconomyRules);
        var home = world.Households.First(h => !h.IsEmpty && !h.IsHomeless);
        home.Withdraw(food, home.Stock.GetValueOrDefault(food));
        var far = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1),
            new CellCoord(Math.Max(0, near.Location.X - 6), Math.Max(0, near.Location.Y - 6)), 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [food] = 500 }, treasury: Money.Zero,
            prices: new Dictionary<ResourceType, long> { [food] = 2 }, city: near.City);
        world.AddWorkplace(far);
        return (world, home, near, far);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_no_food_at_home_the_household_goes_to_the_stall_that_has_food(bool anyStall)
    {
        var (world, home, near, far) = Village(anyStall);
        var market = BehaviorDecisionSystem.EssentialsMarket(world, home, home.Location, MarketIndex.BuildForTick(world));
        Assert.Equal(anyStall ? far.Id : near.Id, market!.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_someone_with_a_job_or_a_site_can_earn(bool rule)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create(7, needsRules: needs with { Psyche = needs.Psyche with { IncomeNeedNeedsWork = rule } });
        clock.Run(world, 3 * 24);
        long now = world.CurrentDate.TotalHours;
        var child = world.Npcs.First(n => n.IsAlive && n.Employer is null && n.AgeYears(world.CurrentDate) is >= 8 and < 14);
        if (child.Wallet.Amount > 0) child.TryDebitWallet(new Money(child.Wallet.Amount)); // a vontade de renda só pesa sem moeda
        var worker = world.Npcs.First(n => n.IsAlive && n.Employer is not null);
        Assert.Equal(!rule, DecisionContextBuilder.Build(world, child, now).CanEarn);
        Assert.True(DecisionContextBuilder.Build(world, worker, now).CanEarn);
    }
    /// <summary>AD-184 (metrópole seed 2, ano 10): a casa sem comida com uma criança com fome urgente em casa: o crescido que pode pagar
    /// larga o trabalho para comprar. Com comida em casa, ou sem a regra, segue no que fazia.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hungry_child_at_home_with_no_food_sends_a_grown_member_who_can_pay_to_buy(bool rule)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, _) = ScenarioRunner.Create(7, needsRules: needs with { Provisioning = needs.Provisioning with { ChildHungerSendsShopper = rule } });
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        bool IsChild(Npc n) => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child;
        var home = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value).First(h =>
            h.Members.Any(m => world.FindNpc(m) is { IsAlive: true } n && IsChild(n)) && h.Members.Any(m => world.FindNpc(m) is { IsAlive: true } n && !IsChild(n)));
        var child = home.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive && IsChild(n));
        var grown = home.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive && !IsChild(n));
        long now = world.CurrentDate.TotalHours;
        foreach (var m in home.Members) world.FindNpc(m)!.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        home.Withdraw(food, home.Stock.GetValueOrDefault(food));
        child.MoveTo(home.Location, now);
        child.SetHunger(5, now);
        grown.CreditWallet(new Money(500));
        world.Workplaces.First(w => w.City == grown.City).Deposit(food, 50, world.EconomyRules); // uma banca com comida
        Assert.True(LivingWorld.Simulation.Crime.Theft.CanBuy(world, grown, food.Id));
        Assert.Equal(rule, BehaviorDecisionSystem.HouseHungerSendsShopper(world, grown, LivingWorld.Domain.Behavior.ActionType.Work, now));
        home.Deposit(food, 3);
        Assert.False(BehaviorDecisionSystem.HouseHungerSendsShopper(world, grown, LivingWorld.Domain.Behavior.ActionType.Work, now));
    }

    /// <summary>#1215 (vila semente 26): o avô sem moeda com fome urgente e a despensa vazia mandam comprar quem pode pagar, por mais que ele goste do
    /// trabalho. Quem tem com que comprar cuida de si; com comida em casa, ou sem a regra, cada um segue no que fazia.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_hungry_elder_without_money_sends_the_member_who_can_pay_to_buy(bool rule)
    {
        var (world, home, elder, earner) = ElderAndEarner(rule);
        long now = world.CurrentDate.TotalHours;
        bool Goes(LivingWorld.Domain.Behavior.ActionType doing) => BehaviorDecisionSystem.HouseHungerSendsShopper(world, earner, doing, now);
        Assert.Equal(rule, Goes(LivingWorld.Domain.Behavior.ActionType.Work));
        Assert.False(Goes(LivingWorld.Domain.Behavior.ActionType.Sleep)); // à noite dorme

        elder.CreditWallet(new Money(500)); // com moeda e de pé, vai ele
        Assert.False(Goes(LivingWorld.Domain.Behavior.ActionType.Work));
        elder.TryDebitWallet(new Money(elder.Wallet.Amount));
        elder.SetHunger(90, now);
        Assert.False(Goes(LivingWorld.Domain.Behavior.ActionType.Work));
        elder.SetHunger(20, now);
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 3);
        Assert.False(Goes(LivingWorld.Domain.Behavior.ActionType.Work));
    }

    /// <summary>A casa de um velho sem moeda (com a despensa vazia e fome) e de um crescido que pode pagar, com uma banca com comida.</summary>
    private static (WorldState World, LivingWorld.Domain.Population.Family.Household Home, Npc Elder, Npc Earner) ElderAndEarner(bool rule)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, _) = ScenarioRunner.Create(7, needsRules: needs with { Provisioning = needs.Provisioning with { DependentHungerSendsShopper = rule } });
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long now = world.CurrentDate.TotalHours;
        var home = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value).First(h =>
            h.Members.Count(m => world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= 20) >= 2);
        var grown = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20).OrderByDescending(n => n.AgeYears(world.CurrentDate)).ToList();
        foreach (var m in home.Members)
        {
            world.FindNpc(m)!.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, now);
            world.FindNpc(m)!.SetHunger(90, now);
        }
        home.Withdraw(food, home.Stock.GetValueOrDefault(food));
        var (elder, earner) = (grown[0], grown[1]);
        if (elder.Wallet.Amount > 0) elder.TryDebitWallet(new Money(elder.Wallet.Amount));
        elder.SetHunger(20, now);
        earner.CreditWallet(new Money(500));
        world.Workplaces.First(w => w.City == earner.City).Deposit(food, 50, world.EconomyRules);
        return (world, home, elder, earner);
    }
}
