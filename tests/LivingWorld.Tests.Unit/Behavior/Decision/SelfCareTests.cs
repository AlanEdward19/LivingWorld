using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Relief;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>O cuidado do dia a dia (<see cref="SelfCareRules"/>): cada regra ligada contra a mesma cena sem o bloco.</summary>
public sealed class SelfCareTests
{
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
    private static readonly Personality Careless = Personality.Create(0, 0, 0, 0, 0, 0, 0, 0, 0, 0).Value!;

    /// <summary>Com as duas regras que o padrão deixa desligadas: a refeição curta e a ceia antecipada.</summary>
    private static readonly SelfCareRules Meals = SelfCareRules.Default with { MealMinutes = 30, DrinkMinutes = 10, SupperLeadHours = 3 };

    private static (WorldState World, WorldClock Clock) Village(SelfCareRules? care, ulong seed = 7) =>
        ScenarioRunner.Create(seed, needsRules: ScenarioRunner.DefaultNeedsRules with { SelfCare = care });

    /// <summary>Uma casa só com estas idades, todos nela, à toa e com moeda, e a despensa dada.</summary>
    private static (Household Home, List<Npc> People) House(WorldState world, long food, long water, Personality personality, params int[] ages)
    {
        long now = world.CurrentDate.TotalHours;
        var near = world.Households.First(h => !h.IsEmpty && !h.IsHomeless);
        var people = ages.Select(age =>
        {
            var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", Sex.Female, world.CurrentDate.AddYears(-age), new CultureId(1), near.Location, null, null, household: null,
                health: 100, personality: personality, profession: new ProfessionType(1), currentLocation: near.Location, wallet: new Money(age >= 15 ? 500 : 0), city: near.City);
            world.AddNpc(npc);
            npc.SetHunger(100, now);
            npc.SetThirst(100, now);
            return npc;
        }).ToList();
        var stock = new Dictionary<ResourceType, long>();
        if (food > 0) stock[new ResourceType(world.EconomyRules.FoodResourceId)] = food;
        if (water > 0) stock[new ResourceType(world.EconomyRules.WaterResourceId)] = water;
        var home = new Household(world.NextHouseholdIdAndAdvance(), near.Location, people[0].Id, [.. people.Select(p => p.Id)], stock, city: near.City);
        world.AddHousehold(home);
        foreach (var p in people) p.JoinHousehold(home.Id);
        return (home, people);
    }

    private static void Fond(WorldState world, Npc from, Npc to) =>
        world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 80);

    // #1390, #1392
    [Fact]
    public void A_meal_takes_half_an_hour_and_a_drink_ten_minutes()
    {
        foreach (var care in new[] { Meals, null })
        {
            var (world, _) = Village(care);
            var (_, people) = House(world, 50, 50, Mid, 30);
            var catalog = ScenarioRunner.DefaultActionCatalog;
            long now = world.CurrentDate.TotalHours;
            people[0].SetHunger(20, now);
            long meal = ObjectUse.DurationMs(world, people[0], ActionType.Eat, catalog);
            Assert.Equal(care is null ? null : 30 * 60_000L, SelfCare.MealMs(world, people[0]));
            Assert.True(care is null ? meal > WorldMillis.PerHour : meal <= 30 * 60_000L, $"{meal / 60_000} min");
            Assert.False(SelfCare.OnlyDrinks(world, people[0]));
            people[0].SetHunger(95, now);
            people[0].SetThirst(20, now);
            people[0].SetCurrentAction(ActionType.Eat, now);
            Assert.Equal(care is not null, SelfCare.OnlyDrinks(world, people[0]));
            Assert.Equal(care?.Texts["drink"], LivingWorld.Simulation.Players.PlayerTasks.ThoughtOf(world, people[0])); // o balão diz que bebe, não que come
            if (care is not null) Assert.Equal(10 * 60_000L, SelfCare.MealMs(world, people[0]));
        }
    }

    // #1392: cada duração vale por si
    [Fact]
    public void A_short_drink_can_be_declared_without_the_short_meal()
    {
        var (world, _) = Village(SelfCareRules.Default with { DrinkMinutes = 10 });
        Assert.Null(world.NeedsRules.SelfCare!.Problem());
        Assert.NotNull((Meals with { DrinkMinutes = 31 }).Problem());
        var npc = House(world, 50, 50, Mid, 30).People[0];
        npc.SetHunger(95, world.CurrentDate.TotalHours);
        Assert.Equal(10 * 60_000L, SelfCare.MealMs(world, npc));
        npc.SetHunger(20, world.CurrentDate.TotalHours);
        Assert.Null(SelfCare.MealMs(world, npc)); // com fome, as horas do catálogo
    }

    // #1198
    [Fact]
    public void Resting_is_said_only_of_who_is_not_in_need()
    {
        var (world, _) = Village(SelfCareRules.Default);
        long now = world.CurrentDate.TotalHours;
        var npc = House(world, 5, 5, Mid, 30).People[0];
        npc.SetSleep(100, now);
        npc.SetCurrentAction(ActionType.Idle, now);
        Assert.Equal("rest", RoutineWhy.Reason(world, npc));
        npc.SetHunger(5, now);
        Assert.Null(RoutineWhy.Reason(world, npc));
    }

    // #1358
    [Fact]
    public void Who_leaves_the_portion_does_not_sit_at_the_table_in_the_childs_place()
    {
        foreach (var care in new[] { SelfCareRules.Default, null })
        {
            var (world, clock) = Village(care);
            long now = world.CurrentDate.TotalHours;
            var (home, people) = House(world, 1, 50, Mid, 40, 3);
            Fond(world, people[0], people[1]);
            foreach (var p in people)
            {
                p.SetHunger(5, now);
                p.SetSleep(100, now);
                p.SetSocial(100, now);
            }

            var seen = DecisionContextBuilder.Build(world, people[0], now);
            Assert.Equal(care is not null, seen.LeavesMeal);
            Assert.Equal(care is null, BehaviorDecisionSystem.EatUtilityOf(seen, world.EconomyRules) > 50); // a porção dela não o chama à mesa
            if (care is null) continue;
            foreach (var p in people) world.ReplaceNpcWake(p.Id.Value, now + 1);
            for (int h = 0; h < 12 && people[1].HungerAt(world.CurrentDate.TotalHours) < 30; h++) clock.Run(world, 1);
            Assert.True(people[1].HungerAt(world.CurrentDate.TotalHours) >= 30, "a criança comeu a porção");
        }
    }

    // #1358
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)] // há a porção dela e a dele: come
    public void The_last_portion_is_left_for_the_hungry_small_child(long food, bool leaves)
    {
        var (world, _) = Village(SelfCareRules.Default);
        long now = world.CurrentDate.TotalHours;
        var (home, people) = House(world, food, 5, Mid, 40, 1, 20);
        Fond(world, people[0], people[1]);
        people[0].SetHunger(5, now);
        people[1].SetHunger(5, now);
        Assert.Equal(leaves, SelfCare.LeavesForChild(world, home, people[0], now));
        Assert.False(SelfCare.LeavesForChild(world, home, people[1], now)); // a criança come

        people[1].SetHunger(90, now);
        Assert.False(SelfCare.LeavesForChild(world, home, people[0], now)); // sem fome, não espera por ela
    }

    // #1358
    [Fact]
    public void The_portion_is_only_left_for_a_child_who_is_at_home()
    {
        var (world, _) = Village(SelfCareRules.Default);
        long now = world.CurrentDate.TotalHours;
        var (home, people) = House(world, 1, 5, Mid, 40, 3);
        Fond(world, people[0], people[1]);
        foreach (var p in people) p.SetHunger(5, now);
        Assert.True(SelfCare.LeavesForChild(world, home, people[0], now));
        people[1].MoveTo(new CellCoord(home.Location.X + 5, home.Location.Y), now);
        Assert.False(SelfCare.LeavesForChild(world, home, people[0], now));
    }

    // #1358: quem deixa a porção não fica sentado à mesa
    [Fact]
    public void Who_leaves_the_portion_does_not_pick_eating_hour_after_hour()
    {
        int HoursAtTable(SelfCareRules? care)
        {
            var (world, clock) = ScenarioRunner.Create(7, inventionRules: ScenarioRunner.DefaultInventionRules, needsRules: ScenarioRunner.DefaultNeedsRules with { SelfCare = care });
            var (home, people) = House(world, 1, 50, Mid, 40, 3);
            var food = new ResourceType(world.EconomyRules.FoodResourceId);
            Fond(world, people[0], people[1]);
            foreach (var p in people) world.ReplaceNpcWake(p.Id.Value, world.CurrentDate.TotalHours + 1);
            int eating = 0;
            for (int h = 0; h < 10; h++)
            {
                long now = world.CurrentDate.TotalHours;
                people[0].SetHunger(12, now);
                people[1].SetHunger(5, now); // segue com fome, e a última porção segue lá
                foreach (var p in people) { p.SetThirst(100, now); p.SetSleep(100, now); p.SetSocial(100, now); }
                if (home.Stock.GetValueOrDefault(food) is var left && left < 1) home.Deposit(food, 1); else if (left > 1) home.Withdraw(food, left - 1);
                foreach (var p in people) p.MoveTo(home.Location, now);
                Assert.Equal(care is null, BehaviorDecisionSystem.MealTimeAtHome(world, people[0], ActionType.Idle, now));
                clock.Run(world, 1);
                if (people[0].CurrentAction == ActionType.Eat && home.Stock.GetValueOrDefault(food) <= 1) eating++; // com a compra em casa há para os dois
            }

            return eating;
        }

        Assert.True(HoursAtTable(null) > 2);
        Assert.Equal(0, HoursAtTable(SelfCareRules.Default));
    }

    [Fact]
    public void Who_does_not_care_or_is_starving_much_longer_eats_anyway()
    {
        var (world, clock) = Village(SelfCareRules.Default);
        clock.Run(world, 100);
        long now = world.CurrentDate.TotalHours;
        var (home, people) = House(world, 1, 5, Careless, 40, 1);
        people[1].SetHunger(0, now);
        Assert.False(SelfCare.LeavesForChild(world, home, people[0], now)); // sem laço nem responsabilidade: a pessoa realista de má vontade
        Fond(world, people[0], people[1]);
        Assert.True(SelfCare.LeavesForChild(world, home, people[0], now));
        long later = now + SelfCareRules.Default.OwnHungerFirstHours + 1;
        people[0].SetHungerDecayRate(1, now);
        people[0].SetHunger(0, now);
        people[1].SetHunger(0, later);
        Assert.False(SelfCare.LeavesForChild(world, home, people[0], later), $"{people[0].HungerNeed.TicksAtZero(later)} e {people[1].HungerNeed.TicksAtZero(later)}; {later}"); // não morre para dar de comer

        people[0].SetHunger(0, now);
        people[1].SetHunger(0, now);
        Assert.False(SelfCare.LeavesForChild(world, home, people[0], later)); // os dois em zero desde a mesma hora: o limite é dele, e chega

        var (before, _) = Village(null);
        var (oldHome, old) = House(before, 1, 5, Mid, 40, 1);
        Fond(before, old[0], old[1]);
        old[1].SetHunger(0, before.CurrentDate.TotalHours);
        Assert.False(SelfCare.LeavesForChild(before, oldHome, old[0], before.CurrentDate.TotalHours));
    }

    [Fact]
    public void The_ration_of_the_job_goes_to_the_hungry_child_who_is_there()
    {
        var (world, _) = Village(SelfCareRules.Default);
        long now = world.CurrentDate.TotalHours;
        var (home, people) = House(world, 0, 5, Mid, 40, 1);
        Fond(world, people[0], people[1]);
        people[0].SetHunger(5, now);
        people[1].SetHunger(5, now);
        Assert.Equal(people[1], SelfCare.ChildToFeedHere(world, home, people[0], now));
        people[1].MoveTo(new CellCoord(people[0].CurrentLocation.X + 5, people[0].CurrentLocation.Y), now);
        Assert.Null(SelfCare.ChildToFeedHere(world, home, people[0], now)); // longe dela, come
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_small_child_taken_to_the_granary_eats_there_too(bool on)
    {
        var (world, _) = ScenarioRunner.Create(23, dearthRules: DearthRules.Default, needsRules: ScenarioRunner.DefaultNeedsRules with { SelfCare = on ? SelfCareRules.Default : null });
        long now = world.CurrentDate.TotalHours;
        var farm = world.Workplaces.OrderBy(w => w.Id.Value).First(w => world.FindCropAt(w.Location) is not null);
        world.FindCropAt(farm.Location)!.StoreBarn(20_000);
        var (_, people) = House(world, 0, 5, Mid, 40, 1);
        foreach (var p in people)
            if (p.Wallet.Amount > 0) p.TryDebitWallet(p.Wallet);
        Assert.True(DearthKitchen.Open(world, farm, rationing: true, 20_000, seedMissing: 0, days: 10) > 0);
        world.CurrentDate = world.CurrentDate.AddHours(DearthRules.Default.Kitchen!.RollHours); // passada a hora do rol
        now = world.CurrentDate.TotalHours;
        foreach (var p in people)
        {
            p.MoveTo(farm.Location, now);
            p.SetHunger(5, now);
        }

        Assert.True(DearthKitchen.TryServe(world, people[0], now));
        Assert.True(people[0].HungerAt(now) > 30);
        Assert.Equal(on, people[1].HungerAt(now) > 30); // sem a regra, quem foi junto não comia
    }

    // #1292
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_sleeping_adult_wakes_for_the_child_who_has_nothing_to_eat_or_drink(bool thirst)
    {
        foreach (var care in new[] { SelfCareRules.Default, null })
        {
            var (world, _) = Village(care);
            long now = world.CurrentDate.TotalHours;
            var (home, people) = House(world, thirst ? 5 : 0, thirst ? 0 : 5, Mid, 30, 32, 6);
            world.Workplaces.First(w => w.City == people[0].City).Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 50, world.EconomyRules); // há o que comprar na cidade
            var (first, second, child) = (people[0], people[1], people[2]);
            first.SetCurrentAction(ActionType.Sleep, now);
            second.SetCurrentAction(ActionType.Sleep, now);
            if (thirst) child.SetThirst(3, now); else child.SetHunger(3, now);
            if (care is null)
            {
                Assert.Null(SelfCare.AnswersCall(world, first, now));
                continue;
            }

            Assert.NotNull(SelfCare.AnswersCall(world, first, now));
            Assert.Null(SelfCare.AnswersCall(world, second, now)); // um só levanta
            second.SetCurrentAction(ActionType.Idle, now);
            Assert.Null(SelfCare.AnswersCall(world, first, now)); // há um adulto acordado em casa
            if (!thirst)
            {
                Assert.True(second.TryDebitWallet(second.Wallet).IsSuccess);
                Assert.NotNull(SelfCare.AnswersCall(world, first, now)); // acordado, mas sem moeda: não pode buscar, e não impede quem pode
            }

            second.SetCurrentAction(ActionType.Sleep, now);
            home.Deposit(new ResourceType(thirst ? world.EconomyRules.WaterResourceId : world.EconomyRules.FoodResourceId), 3);
            Assert.Null(SelfCare.AnswersCall(world, first, now)); // há na despensa
        }
    }

    // #1229
    [Fact]
    public void The_young_who_live_alone_buy_for_themselves()
    {
        foreach (var care in new[] { SelfCareRules.Default, null })
        {
            var (world, _) = Village(care);
            var (_, alone) = House(world, 0, 0, Mid, 12);
            var (_, small) = House(world, 0, 0, Mid, 7);
            var (_, kept) = House(world, 0, 0, Mid, 12, 40);
            Assert.Equal(care is not null, SelfCare.BuysForSelf(world, alone[0]));
            Assert.False(SelfCare.BuysForSelf(world, small[0]));
            Assert.False(SelfCare.BuysForSelf(world, kept[0]));
        }
    }

    // #1229
    [Fact]
    public void The_young_who_live_alone_do_not_stay_hungry_beside_a_market_with_food()
    {
        int HoursToEat(SelfCareRules? care)
        {
            var (world, clock) = Village(care);
            var (home, people) = House(world, 0, 20, Mid, 12);
            var npc = people[0];
            long now = world.CurrentDate.TotalHours;
            npc.CreditWallet(new Money(5_000));
            npc.SetDevelopment(world.Npcs.First(n => n.AgeYears(world.CurrentDate) is >= 10 and < 14 && !world.OntogenyRules.IsEligible(n.Development, ActionType.Buy)).Development); // ainda não sabe comprar
            npc.SetHunger(5, now);
            npc.SetSleep(100, now);
            var food = new ResourceType(world.EconomyRules.FoodResourceId);
            foreach (var w in world.Workplaces) if (w.City == npc.City) w.Deposit(food, 50, world.EconomyRules);
            world.ReplaceNpcWake(npc.Id.Value, now + 1);
            for (int h = 1; h <= 20; h++)
            {
                clock.Run(world, 1);
                Assert.True(npc.Household == home.Id && home.Members.Count == 1, "mora só o tempo todo da medida");
                if (npc.HungerAt(world.CurrentDate.TotalHours) >= 30) return h;
            }

            return int.MaxValue;
        }

        var (with, without) = (HoursToEat(SelfCareRules.Default), HoursToEat(null));
        Assert.True(with <= 12 && without == int.MaxValue, $"com a regra come em {with} h; sem, em {without} h");
    }

    // #999
    [Fact]
    public void Who_is_getting_hungry_has_supper_in_the_last_hours_before_bed()
    {
        int Suppers(SelfCareRules? care, int hunger)
        {
            var (world, _) = Village(care);
            var npc = House(world, 20, 20, Mid, 30).People[0];
            int n = 0;
            for (int h = 0; h < 24; h++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(1);
                long now = world.CurrentDate.TotalHours;
                npc.SetHunger(hunger, now);
                if (SelfCare.SupperBeforeBed(world, npc, ActionType.Idle, world.ActionCatalog, world.LifeStageRules.LifeStageOf(30), now)) n++;
            }

            return n;
        }

        Assert.InRange(Suppers(Meals, 45), 1, Meals.SupperLeadHours);
        Assert.Equal(0, Suppers(Meals, 100)); // sem fome não se janta de novo
        Assert.Equal(0, Suppers(SelfCareRules.Default, 45)); // desligada por padrão
        Assert.Equal(0, Suppers(null, 45));
    }

    // #1010
    [Fact]
    public void An_idle_order_that_has_run_out_does_not_hide_the_next_need()
    {
        var (world, _) = Village(SelfCareRules.Default);
        var (_, people) = House(world, 5, 5, Mid, 30);
        var npc = people[0];
        Assert.Equal(1_000, SelfCare.IdleOrderEndMs(world, npc, ActionType.Idle, 1_000, 5_000)); // ninguém conduz: o fim é o fim
        Assert.True(npc.Incarnate("quem-joga").IsSuccess);
        npc.SetControlledAction(ActionType.Idle);
        Assert.Equal(5_000 + WorldMillis.PerHour, SelfCare.IdleOrderEndMs(world, npc, ActionType.Idle, 1_000, 5_000));
        Assert.Equal(9_000, SelfCare.IdleOrderEndMs(world, npc, ActionType.Idle, 9_000, 5_000));
    }

    // #1232
    [Fact]
    public void Who_dies_while_finishing_an_action_starts_nothing_else()
    {
        foreach (var care in new[] { SelfCareRules.Default, null })
        {
            var (world, start) = Village(care);
            var killer = new DiesArriving(world);
            var clock = new WorldClock(start.Systems, start.MaxIterationsPerTick, killer);
            for (int day = 0; day < 40 && killer.Dead.Count < 3; day++)
            {
                clock.Run(world, 24);
                var left = world.AliveNpcIndex.Alive.FirstOrDefault(n => n.AgeYears(world.CurrentDate) >= 20 && n.Household is { } h && world.FindHousehold(h) is { Members.Count: > 2, IsHomeless: false });
                if (left is null) break;
                left.MoveTo(new CellCoord(left.CurrentLocation.X + 3, left.CurrentLocation.Y), world.CurrentDate.TotalHours);
                world.Invention!.Carry(left.Id.Value, world.EconomyRules.FoodResourceId, 3); // o que levava fica no lugar, e alguém de casa vai buscar
                NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler), left, WorldEventKind.Death, "teste");
            }

            Assert.True(killer.Dead.Count > 0, "ninguém foi buscar o que ficou");
            int started = killer.Dead.Count(d => d.Npc.CurrentAction != d.Action || d.Npc.ActionStartedAtMs != d.StartedAtMs);
            if (care is null) Assert.True(started > 0, "o controle precisa começar outra ação depois de morto"); else Assert.Equal(0, started);
        }
    }

    /// <summary>Mata quem recolhe o que um morto deixou, no instante em que a viagem se completa: a morte no meio da própria decisão.</summary>
    private sealed class DiesArriving(WorldState world) : IWorldEventSink
    {
        public List<(Npc Npc, ActionType? Action, long StartedAtMs)> Dead { get; } = [];

        public void Record(WorldEvent e)
        {
            if (e.Kind != WorldEventKind.LeavingsCollected || !long.TryParse(e.Payload!.Split('|')[1], out long id) || world.FindNpc(new NpcId(id)) is not { IsAlive: true, CurrentAction: ActionType.Travel } npc) return;
            Dead.Add((npc, npc.CurrentAction, npc.ActionStartedAtMs));
            NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler), npc, WorldEventKind.Death, "teste");
        }
    }

    // #1068
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_homeless_elder_moves_into_an_empty_house_or_in_with_someone_who_wants_them(bool vacant)
    {
        foreach (var care in new[] { SelfCareRules.Default, null })
        {
            var (world, clock) = Village(care);
            clock.Run(world, 24);
            var (home, people) = House(world, 60, 60, Mid, 75);
            Assert.Equal(LifeStage.Elder, world.LifeStageRules.LifeStageOf(people[0].AgeYears(world.CurrentDate)));
            Assert.Null(home.Dwelling);
            var other = world.Households.First(h => h != home && h.Dwelling is not null && h.City == home.City && h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 20));
            if (vacant) // uma casa que ficou vazia: quem morava nela foi viver com outros
            {
                var emptied = other.Dwelling!.Value;
                var refuge = world.Households.First(h => h.Dwelling is { } d && d != emptied && h.City == home.City);
                foreach (var h in world.Households.Where(h => h.Dwelling == emptied).ToList()) world.MoveHousehold(h, refuge.Dwelling!.Value, refuge.Location);
            }
            else
                foreach (var m in other.Members) world.GetOrCreateRelationship(new RelationshipKey(m, people[0].Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 100);
            for (int h = 0; h < 24 * 8 && home.Dwelling is null; h++) clock.Run(world, 1);
            Assert.Equal(care is not null, home.Dwelling is not null);
            if (care is not null && !vacant) Assert.NotNull(home.HostedSinceTick);
            Assert.DoesNotContain(world.Ground!.Builds, b => b.Household == home.Id.Value); // idoso sozinho não abre obra
        }
    }

    // #978
    [Fact]
    public void A_baby_sleeps_through_the_night_and_no_loneliness_keeps_it_up()
    {
        // o mundo de antes: sem este cuidado e sem o plano do dia (#1428), que já acalma a casa à noite e sozinho dava mais sono ao bebê
        var psyche = ScenarioRunner.DefaultNeedsRules.Psyche;
        double[] Hours(SelfCareRules? care)
        {
            var (world, clock) = ScenarioRunner.Create(7, needsRules: ScenarioRunner.DefaultNeedsRules with { SelfCare = care, Psyche = care is null ? psyche with { KeepsDayPlan = null } : psyche });
            clock.Run(world, 24 * 20);
            var (asleep, all) = (new long[3], new long[3]);
            for (int h = 0; h < 24 * 20; h++)
            {
                clock.Run(world, 1);
                foreach (var n in world.AliveNpcIndex.Alive)
                {
                    int age = n.AgeYears(world.CurrentDate), band = age < 4 ? 0 : age < 12 ? 1 : 2;
                    if (age >= 16) continue;
                    all[band]++;
                    if (n.CurrentAction == ActionType.Sleep) asleep[band]++;
                }
            }

            Assert.All(all, a => Assert.True(a > 24 * 20, "a vila precisa de crianças de cada idade"));
            return [.. all.Select((a, i) => 24.0 * asleep[i] / a)];
        }

        var (with, without) = (Hours(SelfCareRules.Default), Hours(null));
        var fed = Hours(Meals); // com a ceia antecipada a fome não corta a noite do adolescente
        string told = $"com: {string.Join(' ', with.Select(h => h.ToString("F1")))}; e a ceia: {string.Join(' ', fed.Select(h => h.ToString("F1")))}; sem: {string.Join(' ', without.Select(h => h.ToString("F1")))}";
        Assert.True(with[0] is > 10 and < 15 && without[0] < 8, told);
        Assert.True(fed[0] is > 10 and < 15 && with[1] is > 8.5 and < 12 && fed[1] is > 8.5 and < 12 && fed[2] is > 7.5 and < 11, told); // dos 4 aos 11 e dos 12 aos 15
    }

    // #1392, caso 1
    [Fact]
    public void Someone_let_go_in_the_street_hungry_is_done_eating_within_the_hour()
    {
        foreach (var care in new[] { Meals, null })
        {
            var (world, clock) = Village(care);
            clock.Run(world, 24 * 3 + 9);
            var npc = world.AliveNpcIndex.Alive.First(n => n.AgeYears(world.CurrentDate) is > 20 and < 50 && n.Household is { } h
                && world.EconomyRules.FoodIn(world.FindHousehold(h)!.Stock) > 5);
            Assert.True(npc.Incarnate("quem-joga").IsSuccess);
            npc.MoveTo(new CellCoord(npc.CurrentLocation.X + 1, npc.CurrentLocation.Y), world.CurrentDate.TotalHours);
            npc.SetHunger(5, world.CurrentDate.TotalHours);
            npc.ReleaseController();
            world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + 1);
            long eatingSince = 0, longest = 0;
            for (int m = 0; m < 180; m++)
            {
                clock.Tick(world, 60_000);
                long ms = world.CurrentDate.TotalMilliseconds;
                if (npc.CurrentAction != ActionType.Eat) { eatingSince = 0; continue; }
                if (eatingSince == 0) eatingSince = ms;
                longest = Math.Max(longest, ms - eatingSince);
            }

            Assert.True(care is null ? longest > 60 * 60_000 : longest <= 31 * 60_000, $"{longest / 60_000} min comendo");
            Assert.True(npc.HungerAt(world.CurrentDate.TotalHours) > 60, $"fome {npc.HungerAt(world.CurrentDate.TotalHours)}");
        }
    }

    [Fact]
    public void The_scenario_block_defaults_turns_off_and_names_the_bad_field()
    {
        var rules = ScenarioRunner.DefaultNeedsRules with { SelfCare = null };
        NeedsRules? Load(string? block, out string? error)
        {
            var root = new JsonObject();
            if (block is not null) root["SelfCare"] = JsonNode.Parse(block);
            var result = SelfCareScenarioBlock.Apply(root, rules);
            error = result.Error;
            return result.IsSuccess ? result.Value : null;
        }

        Assert.Equal(SelfCareRules.Default, Load(null, out _)!.SelfCare);
        Assert.Null(Load("""{"Enabled": false}""", out _)!.SelfCare);
        Assert.Equal(45, Load("""{"MealMinutes": 45}""", out _)!.SelfCare!.MealMinutes);
        Assert.Null(Load("""{"MealMinutes": 241}""", out var error));
        Assert.Contains("MealMinutes", error);
        Assert.Null(Load("""{"ChildSleep": [{"UntilAgeYears": 4, "Hours": 12, "MinHours": 13}]}""", out error));
        Assert.Contains("ChildSleep[0].MinHours", error);
        Assert.Null(Load("""{"Refeicao": 3}""", out error));
        Assert.Contains("Refeicao", error);
    }

    [Fact]
    public void What_comes_turned_off_is_not_written_and_reads_back_the_same()
    {
        string off = System.Text.Json.JsonSerializer.Serialize(SelfCareRules.Default), on = System.Text.Json.JsonSerializer.Serialize(Meals);
        foreach (var field in new[] { "MealMinutes", "DrinkMinutes", "SupperLeadHours" })
        {
            Assert.DoesNotContain(field, off);
            Assert.Contains(field, on);
        }

        var back = System.Text.Json.JsonSerializer.Deserialize<SelfCareRules>(on)!;
        Assert.Equal((30, 10, 3), (back.MealMinutes, back.DrinkMinutes, back.SupperLeadHours));
        Assert.Equal(0, System.Text.Json.JsonSerializer.Deserialize<SelfCareRules>(off)!.MealMinutes);
    }
}
