using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#163: cada viés é um termo do rastro que, mexido, muda a escolha; e a crença de preço só aprende do que se vê ou se ouve.</summary>
public class BiasTests
{
    private static readonly NeedsRules Rules = ScenarioRunner.DefaultNeedsRules;
    private static readonly EconomyRules Economy = ScenarioRunner.DefaultEconomyRules;
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
    private static readonly CellCoord Home = new(10, 10);

    // ---------------- termos ----------------

    private static DecisionContext Ctx(BiasSnapshot bias, int hunger = 80, int social = 60, int sleep = 80, long food = 8, long wallet = 60)
    {
        var home = new HouseholdSnapshot(new HouseholdId(1), new Dictionary<ResourceType, long>
        {
            [new ResourceType(Economy.FoodResourceId)] = food,
            [new ResourceType(Economy.WaterResourceId)] = 100,
        }, [new NpcId(1), new NpcId(2)]);
        return new DecisionContext(new NpcId(1), 10, new NeedsSnapshot(hunger, 90, sleep, social), new BodySnapshot(1.75, 70, 30, 1.0, 1.0),
            home, [], [], [], [], Mid, CurrentAction: null, WalletAmount: wallet, ProvisionTargetDays: 14, FoodUnitPrice: 2, Bias: bias);
    }

    private static double Score(DecisionContext ctx, ActionType action, UtilityTerm? knockout = null) =>
        BehaviorDecisionSystem.ScoreOf(ctx, action, Rules, Economy, null, default, ForesightMechanic.EmptyPreviews, knockout: knockout);

    private static ActionType Choice(DecisionContext ctx) =>
        BehaviorDecisionSystem.SelectByUtility(ctx, Rules, Economy, continuityAction: null).Action;

    public static TheoryData<UtilityTerm> Terms => [UtilityTerm.FutureDiscount, UtilityTerm.LossAversion, UtilityTerm.Habit, UtilityTerm.PeerImitation, UtilityTerm.Belief];

    private static (BiasSnapshot Bias, ActionType Action, int Sign) CaseOf(UtilityTerm term) => term switch
    {
        UtilityTerm.FutureDiscount => (new BiasSnapshot(PatienceGap: -0.4f), ActionType.Buy, -1),
        UtilityTerm.LossAversion => (new BiasSnapshot(LossGap: 1f), ActionType.Buy, -1),
        UtilityTerm.Habit => (new BiasSnapshot(HabitAction: ActionType.Socialize, HabitPull: 1f), ActionType.Socialize, 1),
        UtilityTerm.PeerImitation => (new BiasSnapshot(PeerActions: 2UL << (4 * (int)ActionType.Socialize), Company: 2), ActionType.Socialize, 1),
        _ => (new BiasSnapshot(MarketDanger: 1f), ActionType.Buy, -1),
    };

    /// <summary>O termo entra na soma com o sinal esperado, some com a intervenção (knockout) e some com o viés neutro.</summary>
    [Theory]
    [MemberData(nameof(Terms))]
    public void A_bias_term_is_part_of_the_score_and_leaves_with_the_intervention(UtilityTerm term)
    {
        var (bias, action, sign) = CaseOf(term);
        var ctx = Ctx(bias);
        double with = Score(ctx, action), without = Score(ctx, action, term), neutral = Score(Ctx(default), action);

        Assert.Equal(sign, Math.Sign(with - without));
        Assert.Equal(neutral, without, 9);
    }

    /// <summary>Mexer só no viés muda a ação escolhida em alguma situação do dia, e o rastro da nova escolha é o de quem o tem.</summary>
    [Theory]
    [MemberData(nameof(Terms))]
    public void Changing_only_the_bias_changes_the_choice(UtilityTerm term)
    {
        var bias = CaseOf(term).Bias;
        int[] needs = [40, 55, 70, 85];
        var changed =
            from hunger in needs
            from social in needs
            from sleep in needs
            from food in new long[] { 2, 8, 16, 24 }
            where Choice(Ctx(default, hunger, social, sleep, food)) != Choice(Ctx(bias, hunger, social, sleep, food))
            select (hunger, social, sleep, food);
        Assert.NotEmpty(changed);
    }

    [Fact]
    public void A_critical_need_silences_the_purse_and_the_fear_of_the_stall()
    {
        var ctx = Ctx(new BiasSnapshot(PatienceGap: -0.4f, LossGap: 1f, MarketDanger: 1f), hunger: 5);
        Assert.Equal(Score(Ctx(default, hunger: 5), ActionType.Buy), Score(ctx, ActionType.Buy), 9);
    }

    // ---------------- hábito ----------------

    [Fact]
    public void Repeating_an_action_at_the_same_hour_builds_a_habit_and_stopping_loses_it()
    {
        var rules = BiasRules.Default;
        ulong habits = 0;
        for (int day = 0; day < 60; day++) habits = Habit.Did(habits, (int)ActionType.Socialize, 2, day, rules.HabitGain, rules.HabitHalfLifeDays);
        var (action, strength) = Habit.At(habits, 2, 60, rules.HabitHalfLifeDays);
        Assert.Equal((int)ActionType.Socialize, action);
        Assert.True(strength > 0.5, $"força {strength}");
        Assert.True(Habit.At(habits, 2, 60 + (long)(rules.HabitHalfLifeDays * 3), rules.HabitHalfLifeDays).Strength < strength / 4);
        Assert.Equal(0, Habit.At(habits, 1, 60, rules.HabitHalfLifeDays).Strength);
    }

    // ---------------- crença de preço ----------------

    private static readonly CellCoord Near = new(12, 10), FarStall = new(16, 10);

    private sealed record Town(WorldState World, Npc Shopper, Household House, Workplace Dear, Workplace Cheap, MarketIndex Markets);

    /// <summary>Duas bancas que vendem a mesma comida: a mais perto cobra caro, a mais longe barato.</summary>
    private static Town TwoStalls(PriceSource prices = PriceSource.Belief, long dear = 12, long cheap = 2, ulong seed = 7, long? wage = null, CostWeights? travel = null)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var economy = wage is { } monthly ? Economy with { WageByProfession = new Dictionary<int, long> { [1] = monthly } } : Economy;
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, seed, ScenarioRunner.DefaultMap(seed, travel), ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { Prices = prices } } }, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: economy, economyCatalog: ScenarioRunner.DefaultEconomyCatalog,
            familyRules: ScenarioRunner.DefaultFamilyRules, historyRules: HistoryRules.Disabled);
        world.CurrentDate = WorldDate.Epoch(ScenarioRunner.DefaultCalendar).AddYears(80);
        var shopper = Person(world, 1, Home);
        var house = new Household(new HouseholdId(1), Home, shopper.Id, [shopper.Id]);
        world.AddHousehold(house);
        shopper.JoinHousehold(house.Id);
        var type = new LocationType(world.EconomyCatalog.MarketLocationTypeIds.Min());
        var first = Stall(1, Near, dear);
        var second = Stall(2, FarStall, cheap);
        return new Town(world, shopper, house, first, second, MarketIndex.BuildForTick(world));

        Workplace Stall(int id, CellCoord at, long price)
        {
            var food = new ResourceType(world.EconomyRules.FoodResourceId);
            var water = new ResourceType(world.EconomyRules.WaterResourceId);
            var stall = new Workplace(new WorkplaceId(id), type, at, 3, [], new Dictionary<ResourceType, long> { [food] = 500, [water] = 500 },
                new Money(0), new Dictionary<ResourceType, long> { [food] = price, [water] = 1 });
            world.AddWorkplace(stall);
            return stall;
        }
    }

    private static Npc Person(WorldState world, long id, CellCoord at)
    {
        var npc = new Npc(new NpcId(id), $"n{id}", Sex.Female, world.CurrentDate.AddYears(-30), new CultureId(1), at,
            null, null, household: null, health: 100, personality: Mid, profession: new ProfessionType(1), currentLocation: at);
        world.AddNpc(npc);
        return npc;
    }

    private static Workplace? Goes(Town t) => BiasMechanic.MarketOf(t.World, t.Shopper, t.House, Home, t.Dear, t.Markets);

    [Fact]
    public void Who_does_not_know_the_cheaper_stall_buys_at_the_dearer_one_and_who_saw_it_walks_there()
    {
        var t = TwoStalls();
        Assert.Same(t.Dear, Goes(t));
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        Assert.Same(t.Dear, Goes(t));
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Cheap, t.Markets);
        Assert.Same(t.Cheap, Goes(t));
    }

    /// <summary>A mutação das fases 10 e 11 (copiar o estado do mundo para a crença): o preço muda sem ela ver e a crença fica a velha. O
    /// braço <see cref="PriceSource.Truth"/> é a mutação e falha as duas pontas.</summary>
    [Fact]
    public void A_price_that_changes_out_of_sight_does_not_reach_the_belief()
    {
        var t = TwoStalls();
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Cheap, t.Markets);
        t.Cheap.SetPrice(new ResourceType(t.World.EconomyRules.FoodResourceId), 40);
        Assert.Same(t.Cheap, Goes(t));

        var mutant = TwoStalls(PriceSource.Truth);
        Assert.Same(mutant.Cheap, Goes(mutant)); // sabe sem nunca ter visto
        mutant.Cheap.SetPrice(new ResourceType(mutant.World.EconomyRules.FoodResourceId), 40);
        Assert.Same(mutant.Dear, Goes(mutant)); // e sabe da mudança que ninguém contou
    }

    [Fact]
    public void A_price_told_in_a_talk_is_close_to_the_true_one_and_sends_the_hearer_there()
    {
        var t = TwoStalls();
        var teller = Person(t.World, 2, FarStall);
        BiasMechanic.SawPrice(t.World, teller, t.Cheap, t.Markets);
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        Assert.True(BiasMechanic.TellPrice(t.World, teller, t.Shopper, t.World.CurrentDate.TotalHours));
        var heard = Assert.Single(t.Shopper.Psyche!.Prices!, p => p.Market == t.Cheap.Id.Value);
        Assert.Equal(teller.Id.Value, heard.From);
        Assert.InRange(heard.Price, 1, 3);
        Assert.Same(t.Cheap, Goes(t));
        Assert.False(BiasMechanic.TellPrice(t.World, teller, t.Shopper, t.World.CurrentDate.TotalHours));
    }

    [Theory]
    [InlineData(7, false, false, false)]
    [InlineData(7, true, false, true)]
    [InlineData(7, true, true, false)]
    [InlineData(42, true, false, true)]
    [InlineData(91, true, false, true)]
    public void A_disputed_price_only_justifies_the_trip_with_trust_and_time(ulong seed, bool trustsCheap, bool hungry, bool travels)
    {
        var t = TwoStalls(dear: 30, cheap: 2, seed: seed);
        long tick = t.World.CurrentDate.TotalHours;
        var cheap = Person(t.World, 2, FarStall);
        var dear = Person(t.World, 3, FarStall);
        var food = new ResourceType(t.World.EconomyRules.FoodResourceId);
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        BiasMechanic.SawPrice(t.World, cheap, t.Cheap, t.Markets);
        Assert.True(BiasMechanic.TellPrice(t.World, cheap, t.Shopper, tick));
        Assert.Same(t.Cheap, Goes(t));

        t.Cheap.SetPrice(food, 60);
        BiasMechanic.SawPrice(t.World, dear, t.Cheap, t.Markets);
        Assert.True(BiasMechanic.TellPrice(t.World, dear, t.Shopper, tick));
        Assert.Equal(2, t.Shopper.Psyche!.Prices!.Count(p => p.Market == t.Cheap.Id.Value));
        t.World.GetOrCreateRelationship(new RelationshipKey(t.Shopper.Id, cheap.Id), tick)
            .CopyAxesFrom(Relationship.FromAxes(trustsCheap ? 100 : 0, 50, 50, 0, tick));
        t.World.GetOrCreateRelationship(new RelationshipKey(t.Shopper.Id, dear.Id), tick)
            .CopyAxesFrom(Relationship.FromAxes(trustsCheap ? 0 : 100, 50, 50, 0, tick));
        if (hungry) t.Shopper.SetHunger(10, tick);
        Assert.Same(travels ? t.Cheap : t.Dear, Goes(t));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World));
        var shopper = back.FindNpc(t.Shopper.Id)!;
        var markets = MarketIndex.BuildForTick(back);
        Assert.Equal(travels ? t.Cheap.Id : t.Dear.Id, BiasMechanic.MarketOf(back, shopper,
            back.FindHousehold(t.House.Id), Home, back.FindWorkplace(t.Dear.Id), markets)!.Id);

        var neighbor = Person(t.World, 4, Home);
        Assert.True(BiasMechanic.TellPrice(t.World, t.Shopper, neighbor, tick));
        Assert.False(BiasMechanic.TellPrice(t.World, t.Shopper, neighbor, tick));
        Assert.DoesNotContain(neighbor.Psyche!.Prices!, p => p.Market == t.Cheap.Id.Value);

        t.Cheap.SetPrice(food, 90);
        Assert.Same(travels ? t.Cheap : t.Dear, Goes(t));
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Cheap, t.Markets);
        var observed = Assert.Single(t.Shopper.Psyche!.Prices!, p => p.Market == t.Cheap.Id.Value);
        Assert.Equal(90, observed.Price);
        Assert.Same(t.Dear, Goes(t));
        Assert.True(BiasMechanic.TellPrice(t.World, t.Shopper, neighbor, tick));
        Assert.Contains(neighbor.Psyche!.Prices!, p => p.Market == t.Cheap.Id.Value && p.Price > 60);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(10_000_000, false)]
    public void The_same_conflict_is_worth_checking_only_when_the_trip_is_affordable(long wage, bool travels)
    {
        var travel = new CostWeights(1, 0, new Dictionary<int, double>());
        var t = TwoStalls(dear: 40, cheap: 2, wage: wage, travel: travel);
        long tick = t.World.CurrentDate.TotalHours;
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        foreach (var (person, quote) in new[] { (2, 2), (3, 60) })
        {
            t.Cheap.SetPrice(new ResourceType(t.World.EconomyRules.FoodResourceId), quote);
            var teller = Person(t.World, person, FarStall);
            BiasMechanic.SawPrice(t.World, teller, t.Cheap, t.Markets);
            Assert.True(BiasMechanic.TellPrice(t.World, teller, t.Shopper, tick));
        }
        Assert.Same(travels ? t.Cheap : t.Dear, Goes(t));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(24, false)]
    public void A_delayed_report_can_only_create_a_dispute_while_the_quotes_are_comparable(int hours, bool conflicts)
    {
        var t = TwoStalls();
        var old = Person(t.World, 2, FarStall);
        var recent = Person(t.World, 3, FarStall);
        BiasMechanic.SawPrice(t.World, old, t.Cheap, t.Markets);
        t.World.CurrentDate = t.World.CurrentDate.AddHours(hours);
        t.Cheap.SetPrice(new ResourceType(t.World.EconomyRules.FoodResourceId), 60);
        BiasMechanic.SawPrice(t.World, recent, t.Cheap, t.Markets);
        long tick = t.World.CurrentDate.TotalHours;
        Assert.True(BiasMechanic.TellPrice(t.World, recent, t.Shopper, tick));
        Assert.Equal(conflicts, BiasMechanic.TellPrice(t.World, old, t.Shopper, tick));
        Assert.False(BiasMechanic.TellPrice(t.World, old, t.Shopper, tick));
        var sources = t.Shopper.Psyche!.Prices!.Select(p => (p.From, p.SeenTick));
        var expected = conflicts
            ? new[] { (old.Id.Value, tick - hours), (recent.Id.Value, tick) }
            : new[] { (recent.Id.Value, tick) };
        Assert.Equal(expected, sources);
    }

    [Fact]
    public void Hunger_that_hurts_goes_to_the_nearest_stall()
    {
        var t = TwoStalls();
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Dear, t.Markets);
        BiasMechanic.SawPrice(t.World, t.Shopper, t.Cheap, t.Markets);
        t.Shopper.SetHunger(10, t.World.CurrentDate.TotalHours);
        Assert.Same(t.Dear, Goes(t));
    }

    [Fact]
    public void Prices_and_habits_survive_the_snapshot()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 24 * 40);
        var npc = world.Npcs.First(n => n.IsAlive && n.Habits != 0);
        npc.SetPsyche((npc.Psyche ?? PsycheState.Empty) with { Prices = [new KnownPrice(4, 7, 100, -1)] });
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).FindNpc(npc.Id)!;
        Assert.Equal(npc.Habits, back.Habits);
        Assert.Equal(npc.Psyche!.Prices, back.Psyche!.Prices);
    }

    // ---------------- os vieses ligados e desligados ----------------

    /// <summary>Cada viés tem consumidor: tirá-lo muda o que as pessoas fazem em um ano.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Turning_each_bias_off_changes_the_world()
    {
        var d = BiasRules.Default;
        BiasRules[] arms = [d, d with { FutureDiscount = 0 }, d with { HabitPoints = 0 }, d with { PeerWeight = 0, PeerPoints = 0 }];
        var lives = LivingWorld.Tests.Shared.ParallelSeeds.Map([.. Enumerable.Range(0, arms.Length).Select(i => (ulong)i)], i => LivesAfter(Village(arms[i]), 1));
        for (int i = 1; i < arms.Length; i++) Assert.True(lives[0] != lives[i], $"braço {i} igual ao padrão");
    }

    /// <summary>A aversão à perda pesa onde se arrisca (abrir negócio, emprestar, partir) e onde a compra leva a carteira. Na vila padrão a comida é barata e ela não tem caso em
    /// quatro anos; no cenário do jogo muda ao menos uma de quatro vilas.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Turning_loss_aversion_off_changes_the_villages_of_the_game() =>
        ChangesSomeVillageOfTheGame(BiasRules.Default, BiasRules.Default with { LossAversion = 1, LossAversionSpread = 0 });

    /// <summary>Quem perde o emprego e não vê oficina de casa nem conhece ninguém lá dentro leva dias para achar outro; conhecendo alguém, ou sem o viés, é
    /// no mesmo dia. Na vila padrão todos veem todas as oficinas e o viés não pesa: pesa para o recém-chegado e na cidade grande.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void An_outsider_takes_days_to_hear_of_an_opening_and_an_acquaintance_tells_it_at_once()
    {
        var blind = BiasRules.Default with { JobSightCells = -1 };
        double outsider = DaysToFindWork(blind, knowsSomeone: false), introduced = DaysToFindWork(blind, knowsSomeone: true), told = DaysToFindWork(blind with { JobsByBelief = false }, knowsSomeone: false);

        Assert.Equal(told, introduced);
        Assert.True(outsider >= told + 1, $"de fora {outsider:F1} dias; apresentado {introduced:F1}; sem o viés {told:F1}");
    }

    /// <summary>Média de dias até o novo emprego, um demitido por vez na mesma vila, só com o sistema de emprego correndo. A vila chega igual aos três
    /// braços (a regra medida entra depois dos primeiros dias): senão a vaga que não abre para um não seria a mesma para o outro.</summary>
    private static double DaysToFindWork(BiasRules biases, bool knowsSomeone)
    {
        var (world, clock) = Village(BiasRules.Disabled);
        clock.Run(world, 30 * world.Calendar.HoursPerDay); // #189: na primeira semana o lenheiro novo disputa as mesmas vagas, e só seis ficavam sem disputa
        world.NeedsRules = world.NeedsRules with { Psyche = world.NeedsRules.Psyche with { Biases = biases } };
        var system = new LivingWorld.Simulation.Economy.Labor.EmploymentSystem();
        var workers = world.Npcs.Where(n => n.IsAlive && n.Employer is { } e && world.FindWorkplace(e)!.Employees.Count > 1
            && !world.FindHousehold(n.Household!.Value)!.Members.Any(m => m != n.Id && world.FindNpc(m)!.Employer is not null)).Take(12).ToList();
        Assert.True(workers.Count >= 8, $"{workers.Count} trabalhadores");
        var waits = new List<int>();
        foreach (var npc in workers)
        {
            var workplace = world.FindWorkplace(npc.Employer!.Value)!;
            workplace.Fire(npc.Id);
            var colleagues = workplace.Employees.ToHashSet();
            npc.Fire();
            world.RemoveRelationshipsOf(npc.Id);
            if (knowsSomeone)
                foreach (var other in world.Workplaces.SelectMany(w => w.Employees).ToList()) world.GetOrCreateRelationship(new RelationshipKey(npc.Id, other), world.CurrentDate.TotalHours);
            int days = 0;
            for (; npc.Employer is null && days < 60; days++)
            {
                system.Tick(world, new TickContext(world, world.Rng, world.Scheduler, new NullSink()));
                world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
            }
            if (!workplace.Employees.Any(e => e != npc.Id && !colleagues.Contains(e))) waits.Add(days); // a vaga que outro desempregado tomou não diz quanto se demora a saber dela
        }
        Assert.True(waits.Count >= 7, $"só {waits.Count} vagas sem disputa");
        return waits.Average();
    }

    /// <summary>A oficina com vaga de que ninguém lhe falou não esconde a do lado, onde trabalha quem ele conhece. Falha se a busca voltar a perguntar só da primeira. Com a rua ligada
    /// (a mais perto primeiro) e sem ela (o índice de vagas).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_opening_nobody_told_of_does_not_hide_the_one_a_friend_works_at(bool streets)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        var layout = ScenarioRunner.DefaultCityLayout;
        var (world, clock) = ScenarioRunner.Create(5, needsRules: needs with { Psyche = needs.Psyche with { Biases = BiasRules.Default with { JobSightCells = -1, JobAskChance = 0 } } },
            cityLayout: streets ? layout : layout with { Streets = layout.Streets with { NearestJob = false } });
        clock.Run(world, 4 * world.Calendar.HoursPerDay);
        var farms = world.Workplaces.Where(w => w.LocationType.Id == world.EconomyCatalog.LocationTypeByProfession[1] && w.Employees.Count > 0).ToList();
        var seeker = world.AliveNpcIndex.Alive.First(n => n.Employer is { } e && farms.Any(f => f.Id == e) && world.FindHousehold(n.Household!.Value)!.Members.All(m => m == n.Id || world.FindNpc(m)!.Employer is null));
        world.FindWorkplace(seeker.Employer!.Value)!.Fire(seeker.Id);
        seeker.Fire();
        world.RemoveRelationshipsOf(seeker.Id);
        var system = new LivingWorld.Simulation.Economy.Labor.EmploymentSystem();
        var from = world.FindHousehold(seeker.Household!.Value)!.Location;
        Workplace Shop(int away, params NpcId[] hands)
        {
            var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), farms[0].LocationType, new CellCoord(from.X + away, from.Y), 5, employees: hands, stock: new Dictionary<ResourceType, long>(),
                treasury: new Money(100_000), prices: new Dictionary<ResourceType, long>(), city: seeker.City);
            world.AddWorkplace(shop);
            return shop;
        }
        foreach (var farm in world.Workplaces) while (farm.Employees.Count < farm.MaxVacancies && farm.LocationType == farms[0].LocationType) farm.Hire(new NpcId(900_000 + farm.Id.Value * 1000 + farm.Employees.Count));
        var friend = world.AliveNpcIndex.Alive.First(n => n != seeker && n.Employer is null && n.Household != seeker.Household);
        var stranger = Shop(1);
        var known = Shop(3, friend.Id);
        world.GetOrCreateRelationship(new RelationshipKey(seeker.Id, friend.Id), 0);

        var needsHands = new Dictionary<WorkplaceId, bool> { [stranger.Id] = true, [known.Id] = true };
        var index = LivingWorld.Simulation.Economy.Labor.VacancyIndex.BuildForTick(world);
        Workplace? Finds(bool heardOf) => LivingWorld.Simulation.Economy.Labor.EmploymentSystem.WorkplaceThatHires(world, index, seeker, needs: needsHands, heardOf: heardOf);
        Assert.Same(stranger, Finds(heardOf: false));
        Assert.Same(known, Finds(heardOf: true));
    }

    private sealed class NullSink : IWorldEventSink
    {
        public void Record(WorldEvent evt)
        {
        }
    }

    /// <summary>O perigo lembrado na banca só existe onde há crime. A vila do jogo tem vinte pessoas e um furto a cada poucos anos, quase nunca na banca (em doze vilas, a regra teve
    /// caso em duas em oito anos): nos dois braços, todo ano um adulto em três é roubado na banca de comida, e o que muda é só o que a regra faz com essa lembrança.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Believing_the_market_dangerous_changes_the_world_where_there_is_crime() =>
        ChangesSomeVillageOfTheGame(BiasRules.Default, BiasRules.Default with { BelievedDangerPoints = 0 }, RobSomeAtTheStall);

    private static void RobSomeAtTheStall(WorldState world)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var stalls = world.Workplaces.Where(w => w.Prices.ContainsKey(food)).OrderBy(w => w.Id.Value).ToList();
        Assert.NotEmpty(stalls);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Id.Value % 3 == 0 && n.AgeYears(world.CurrentDate) >= 18).ToList())
            foreach (var stall in stalls)
                PsycheMechanic.Experience(world, npc, LifeEventKind.Robbed, npc.Id.Value + 1, world.CurrentDate.TotalHours, place: stall.Location);
    }

    private static void ChangesSomeVillageOfTheGame(BiasRules on, BiasRules off, Action<WorldState>? everyYear = null)
    {
        BiasRules[] arms = [on, off];
        const int seeds = 4, years = 8;
        string scenario = File.ReadAllText(DefaultScenario());
        var lives = Enumerable.Range(0, arms.Length * seeds).Select(i =>
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(scenario)!.AsObject();
            node["Seed"] = (i % seeds) + 1;
            var life = ScenarioLoaderV2.LoadWorld(node.ToJsonString()).Value;
            life.World.NeedsRules = life.World.NeedsRules with { Psyche = life.World.NeedsRules.Psyche with { Biases = arms[i / seeds] } };
            return life;
        }).ToList();
        for (int year = 0; year < years; year++)
        {
            if (everyYear is not null) lives.ForEach(life => everyYear(life.World));
            var now = LivingWorld.Tests.Shared.ParallelSeeds.Map([.. Enumerable.Range(0, lives.Count).Select(i => (ulong)i)], i => LivesAfter(lives[(int)i], 1));
            if (Enumerable.Range(0, seeds).Any(seed => now[seed] != now[seeds + seed])) return;
        }
        Assert.Fail($"nenhuma das {seeds} vilas mudou em {years} anos");
    }

    private static string DefaultScenario()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "LivingWorld.sln"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "scenarios", "default.json");
    }

    private static (WorldState World, WorldClock Clock) Village(BiasRules biases)
    {
        var needs = ScenarioRunner.DefaultNeedsRules;
        return ScenarioRunner.Create(5, needsRules: needs with { Psyche = needs.Psyche with { Biases = biases } });
    }

    private static string LivesAfter((WorldState World, WorldClock Clock) life, int years)
    {
        life.Clock.Run(life.World, (long)years * life.World.Calendar.HoursPerYear);
        return string.Join("|", life.World.Npcs.OrderBy(n => n.Id.Value).Select(n => $"{n.Id.Value}:{n.CurrentLocation}:{n.Wallet.Amount}:{n.IsAlive}:{n.CurrentAction}"));
    }

    // ---------------- mundo salvo antes ----------------

    /// <summary>Desligada, a vila é a de antes da #163.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_the_rule_off_the_world_has_the_hash_it_had_before_the_rule() =>
        WorldWithout.MatchesBefore("biases");

    [Fact]
    public void Record_world_without_biases_when_explicitly_requested() =>
        WorldWithout.RecordIfRequested("biases");

    [Fact]
    public void A_world_saved_without_biases_opens_with_the_same_hash() =>
        SavedWorld.OpensWithout((world, npc) =>
        {
            world.NeedsRules = world.NeedsRules with { Psyche = world.NeedsRules.Psyche with { Biases = BiasRules.Default } };
            npc.SetPsyche(npc.Psyche! with { Prices = [new KnownPrice(1, 2, 3, 4)] });
            npc.SetHabits(5);
        }, p => p with { Biases = null }, "NeedsRules.Psyche.Biases", "Npcs.0.Psyche.Prices", "Npcs.0.Habits");
}
