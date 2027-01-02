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
        child.CreditWallet(new Money(500)); // #168: a moeda do começo fica com os crescidos; a fome de quem não pode pagar é de outra regra (DependentHungerSendsShopper)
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

    /// <summary>#165: o preso come da despensa da casa e não vai à banca, por mais moeda que tenha: a fome dele manda alguém solto. E quem foi preso com a compra
    /// na cabeça não conta como quem já foi comprar.</summary>
    [Fact]
    public void A_hungry_prisoner_with_money_sends_someone_free_and_is_never_the_shopper()
    {
        var (world, home, elder, earner) = ElderAndEarner(true);
        long now = world.CurrentDate.TotalHours;
        bool Goes() => BehaviorDecisionSystem.HouseHungerSendsShopper(world, earner, LivingWorld.Domain.Behavior.ActionType.Work, now);
        elder.CreditWallet(new Money(500));
        Assert.False(Goes()); // solto e com moeda, vai ele

        LivingWorld.Simulation.Crime.CourtCustody.Put(world, elder, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, elder.CurrentLocation, null, now);
        Assert.True(Goes());
        elder.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Buy, now);
        Assert.False(BehaviorDecisionSystem.HouseholdShopperOut(world, earner, home));
        world.Crime!.Court!.Custody.Clear();
        Assert.True(BehaviorDecisionSystem.HouseholdShopperOut(world, earner, home));
    }

    /// <summary>#1338: o velho que foi à banca sem uma moeda fica lá parado e não traz pão: a casa manda quem pode pagar, em vez de contar com ele.</summary>
    [Fact]
    public void Whoever_stands_at_the_stall_without_a_coin_is_not_the_shopper_of_the_house()
    {
        var (world, home, elder, earner) = ElderAndEarner(true);
        long now = world.CurrentDate.TotalHours;
        elder.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Buy, now);
        Assert.False(BehaviorDecisionSystem.HouseholdShopperOut(world, earner, home));
        Assert.True(BehaviorDecisionSystem.HouseHungerSendsShopper(world, earner, LivingWorld.Domain.Behavior.ActionType.Work, now));

        elder.CreditWallet(new Money(5));
        Assert.True(BehaviorDecisionSystem.HouseholdShopperOut(world, earner, home));
    }

    /// <summary>A prova da issue: por dois meses, quem ganha o pão é sozinho e gosta tanto do trabalho (personalidade e ganho aprendido) que a nota de trabalhar passa a de
    /// encher a despensa. Com a regra o velho sem moeda come; sem ela, a mesma casa o deixa com fome, com dinheiro no bolso e comida na banca.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_elder_eats_even_when_the_only_earner_would_rather_work()
    {
        // #150: dezesseis casas, e não a da semente 7: sem a regra o velho só passa fome em parte delas (9 de 16 antes da personalidade viva, 4 de 16 com ela), e com a regra quase nunca.
        // #1428: a prova pede que a solidão tire da rotina quem ganha o pão; o plano do dia acabou com isso, então ela corre sem ele (os mesmos limites; o mundo de hoje é o teste de baixo).
        // #1338: sobra a madrugada. Quem ganha o pão sai do turno à meia-noite, acha a banca fechada e compra às 10h: até 3 horas numa casa. Em 160 casas de 60 dias isso acontece em 10 na
        // main (2f6314c2b) e em 9 aqui. A segunda trava, no máximo duas casas das dezesseis, pega a piora que se espalha sem passar das 3 horas.
        var houses = Enumerable.Range(1, 16).Select(i => (ulong)i).ToArray();
        var with = houses.AsParallel().AsOrdered().Select(seed => HungryHours(true, seed)).ToList();
        var without = houses.AsParallel().AsOrdered().Select(seed => HungryHours(false, seed)).ToList();
        Assert.True(with.All(h => h <= 3) && with.Count(h => h > 0) <= 2, $"horas de fome crítica do velho: {string.Join(" ", with)} (sem a regra {string.Join(" ", without)})");
        Assert.True(without.Count(h => h > 24) >= 2, $"o controle tem de passar fome: {string.Join(" ", without)}");
    }

    /// <summary>#1428: a mesma casa no mundo de hoje, em que a solidão não tira ninguém da rotina: com ou sem a regra da despensa, quem ganha o pão dorme, trabalha e compra, e o velho
    /// só espera a primeira manhã (a casa começa à meia-noite, sem pão e com ele já faminto).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_elder_eats_in_a_house_that_keeps_its_day()
    {
        var hours = Enumerable.Range(0, 32).AsParallel().AsOrdered().Select(i => HungryHours(i >= 16, (ulong)(i % 16) + 1, dayPlan: true)).ToList();
        Assert.True(hours.All(h => h <= 3), string.Join(" ", hours));
    }

    private static int HungryHours(bool rule, ulong seed, bool dayPlan = false)
    {
        var (world, home, elder, earner, clock) = ElderAndEarnerRunning(rule, seed, dayPlan);
        var gains = new short[LivingWorld.Domain.Cognition.BrainState.Actions * LivingWorld.Domain.Cognition.BrainState.Groups];
        for (int g = 0; g < LivingWorld.Domain.Cognition.BrainState.Groups; g++) gains[(int)LivingWorld.Domain.Behavior.ActionType.Work * LivingWorld.Domain.Cognition.BrainState.Groups + g] = 900;
        foreach (var id in home.Members.Where(m => m != elder.Id && m != earner.Id).ToList()) // a casa é só dos dois
        {
            home.RemoveMember(id);
            world.FindNpc(id)!.LeaveHousehold(world.CurrentDate);
        }
        earner.RewritePersonality(Personality.Create(20, 50, 100, 50, 50, 100, 50, 50, 50, 50).Value!); // aplicado e ambicioso
        int hungry = 0;
        for (int h = 0; h < 60 * 24 && elder.IsAlive && earner.IsAlive; h++)
        {
            earner.SetBrain(new LivingWorld.Domain.Cognition.BrainState((short[])gains.Clone(), new short[LivingWorld.Domain.Cognition.BrainState.Actions]));
            if (elder.Wallet.Amount > 0) elder.TryDebitWallet(new Money(elder.Wallet.Amount));
            earner.SetSocial(5, world.CurrentDate.TotalHours); // a solidão que nada resolve o tira da rotina: é a nota que decide
            clock.Run(world, 1);
            if (elder.HungerAt(world.CurrentDate.TotalHours) <= 5) hungry++;
        }

        return hungry;
    }

    /// <summary>#168, vila 16, ano 79: um homem de 19 anos com 2.264 moedas morreu de fome com comida na banca e um irmão que podia comprar. O
    /// raciocínio dele não alcançava a compra, e a carteira cheia fazia a casa achar que ele se virava. E quem não sabe comprar não é mandado à banca.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_never_learned_to_buy_depends_on_the_house_even_with_coin(bool learned)
    {
        var (world, _, dependent, earner) = ElderAndEarner(rule: true);
        long now = world.CurrentDate.TotalHours;
        dependent.CreditWallet(new Money(2_264));
        var slow = new LivingWorld.Domain.Ontogeny.DevelopmentState(1, 0.92, 0.99, 0.81, 0.79, learned ? 1 : 0.47);
        dependent.SetDevelopment(slow);
        Assert.True(LivingWorld.Simulation.Crime.Theft.CanBuy(world, dependent, world.EconomyRules.FoodResourceId));
        Assert.Equal(!learned, BehaviorDecisionSystem.HouseHungerSendsShopper(world, earner, LivingWorld.Domain.Behavior.ActionType.Work, now));

        earner.SetDevelopment(slow with { Abstraction = 0.47 });
        Assert.False(BehaviorDecisionSystem.HouseHungerSendsShopper(world, earner, LivingWorld.Domain.Behavior.ActionType.Work, now));
    }

    /// <summary>A casa de um velho sem moeda (com a despensa vazia e fome) e de um crescido que pode pagar, com uma banca com comida.</summary>
    private static (WorldState World, LivingWorld.Domain.Population.Family.Household Home, Npc Elder, Npc Earner) ElderAndEarner(bool rule) =>
        ElderAndEarnerRunning(rule) is var (world, home, elder, earner, _) ? (world, home, elder, earner) : default;

    private static (WorldState World, LivingWorld.Domain.Population.Family.Household Home, Npc Elder, Npc Earner, LivingWorld.Simulation.Core.WorldClock Clock) ElderAndEarnerRunning(bool rule, ulong seed = 7, bool dayPlan = true)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var (world, clock) = ScenarioRunner.Create(seed, needsRules: needs with { Psyche = needs.Psyche with { KeepsDayPlan = dayPlan }, Provisioning = needs.Provisioning with { DependentHungerSendsShopper = rule } });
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
        return (world, home, elder, earner, clock);
    }
}
