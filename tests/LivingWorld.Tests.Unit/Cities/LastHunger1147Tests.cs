using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1147, terceira parte: no passo de uma hora, a casa com dinheiro e a despensa vazia que ninguém ia encher e o turno de quem gasta o dobro.</summary>
public class LastHunger1147Tests
{
    private static readonly ResourceType Food = new(1), Water = new(2), Meal = new(3), Beans = new(4);

    /// <summary>O mundo de passo de uma hora, com a Marina e o Rafael em casa, em dia, com dinheiro.</summary>
    private static (WorldState World, Npc Marina, Npc Rafael, Household Home) Hourly(int hour)
    {
        var (world, _, marina, rafael, home) = Week(hour);
        return (world, marina, rafael, home);
    }

    private static (WorldState World, WorldClock Clock, Npc Marina, Npc Rafael, Household Home) Week(int hour, bool floor = true)
    {
        var root = SandboxFixtures.Parse();
        if (!floor) root["Symptoms"] = NoFloor();
        root["Seed"] = 275;
        root["StartHour"] = hour;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        Assert.True(CriticalNeeds.HourChain(world));
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        foreach (var npc in new[] { marina, rafael })
        {
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene", "fun", "social" }) Set(world, npc, need, 95);
            npc.CreditWallet(new Money(2000));
        }

        var home = world.FindHousehold(marina.Household!.Value)!;
        Assert.NotNull(FoodSpoilage.Open(world, home, Now(world)));
        return (world, clock, marina, rafael, home);
    }

    /// <summary>Os sintomas do catálogo sem o piso da fome no enjoo (#837): o enjoo forte recusa tudo.</summary>
    private static System.Text.Json.Nodes.JsonNode NoFloor()
    {
        var symptoms = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Symptoms"]!.DeepClone();
        Assert.True(symptoms["defs"]!.AsArray().Single(d => (string?)d!["id"] == "nausea")!.AsObject().Remove("floor"));
        return symptoms;
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static double Level(WorldState world, Npc npc, string need) => HomeLife.Value(world, npc, need, Now(world)) ?? 100;

    private static void Set(WorldState world, Npc npc, string need, double value) => HomeLife.Add(world, npc, need, value - Level(world, npc, need), Now(world));

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static void Empty(Household home)
    {
        foreach (var r in new[] { Food, Meal, Beans })
            if (home.Stock.GetValueOrDefault(r) is > 0 and var all) home.Withdraw(r, all);
    }

    private static void Start(WorldState world, Npc npc, string use)
    {
        var home = HomeLife.HomeOf(world, npc)!;
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        int piece = Enumerable.Range(0, pieces.Count).First(i => world.ObjectCatalog!.Find(pieces[i].Id)?.Uses?.Any(u => u.Id == use) == true);
        var began = ObjectUsage.Begin(world, Ctx(world), npc, home.Id.Value, piece, use);
        Assert.True(began.IsSuccess, began.Error);
        Assert.Equal(use, npc.BodyTask?.Use);
    }

    /// <summary>Beber água gasta a despensa, mas não é refeição: não segura a compra da casa vazia.</summary>
    [Fact]
    public void Drinking_water_is_not_a_meal_under_way()
    {
        var (world, _, rafael, home) = Hourly(10);
        home.Deposit(Water, 10);
        Set(world, rafael, "thirst", 30);
        Start(world, rafael, "drink");
        Assert.False(Groceries.MealUnderWay(world, home));
    }

    [Fact]
    public void An_empty_house_of_two_buys_groceries_instead_of_one_eating_out()
    {
        var (world, marina, _, home) = Hourly(10);
        Empty(home);
        Set(world, marina, "hunger", 30);
        Assert.True(Groceries.Shop(world, Ctx(world), marina, Now(world)));
        var trip = world.Food!.Of(home.Id.Value)!.Trip;
        Assert.NotNull(trip);
        Assert.Null(trip.Meal); // a compra da casa, não o prato de um
    }

    /// <summary>Sem comida para o dia, quem voltaria para a cama compra antes; com comida para dias, deita.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(60, false)]
    public void Without_food_for_the_day_the_bed_waits_for_the_groceries(int food, bool shops)
    {
        var (world, marina, _, home) = Hourly(8);
        Empty(home);
        home.Deposit(Food, food);
        Set(world, marina, "sleep", 8);
        Assert.Equal(shops, Groceries.Shop(world, Ctx(world), marina, Now(world)));
    }

    /// <summary>Com menos de um dia de comida, a janela da janta não segura a compra da casa.</summary>
    [Fact]
    public void The_dinner_window_does_not_hold_the_groceries_of_an_almost_empty_house()
    {
        var (world, marina, _, home) = Hourly(19);
        Empty(home);
        home.Deposit(Food, 3);
        Set(world, marina, "hunger", 70);
        Assert.True(Groceries.Shop(world, Ctx(world), marina, Now(world)));
        Assert.Null(world.Food!.Of(home.Id.Value)!.Trip!.Meal);
    }

    /// <summary>#837, #971: com o piso do dado, o enjoo forte recusa a comida só até a fome crítica; dali em diante a pessoa come um pouco, enjoada mesmo.</summary>
    [Fact]
    public void Strong_nausea_gives_way_below_the_floor_of_the_data()
    {
        foreach (bool floor in new[] { true, false })
        {
            var (world, clock, _, rafael, home) = Week(8, floor);
            Empty(home);
            home.Deposit(Food, 60);
            Assert.True(BodySymptoms.Start(world, rafael, new SymptomCause("test-nausea", [new SymptomPeak("nausea", 90)], RiseMin: 0, HoldMin: 240, FallMin: 60), Now(world)));
            Set(world, rafael, "hunger", 30);
            Assert.NotNull(BodySymptoms.Refusing(world, rafael, "hunger", Now(world))); // com fome, mas não crítica: recusa como antes
            Set(world, rafael, "hunger", 3);
            Assert.Equal(floor, BodySymptoms.Refusing(world, rafael, "hunger", Now(world)) is null);
            clock.Tick(world);
            if (floor) Assert.True(Level(world, rafael, "hunger") > 20, $"a fome ficou em {Level(world, rafael, "hunger"):F0}"); // sem o piso, o teste abaixo
        }
    }

    /// <summary>Sem o piso, enquanto o enjoo é forte (80 ou mais) nada desce, com a fome a zero e a despensa cheia; quando ele passa, a pessoa come nas horas seguintes, com a comida de casa.</summary>
    [Fact]
    public void Who_gets_over_strong_nausea_eats_in_the_next_hours()
    {
        var (world, clock, _, rafael, home) = Week(8, floor: false);
        Empty(home);
        home.Deposit(Food, 60);
        Assert.True(BodySymptoms.Start(world, rafael, new SymptomCause("test-nausea", [new SymptomPeak("nausea", 90)], RiseMin: 0, HoldMin: 240, FallMin: 60), Now(world)));
        Set(world, rafael, "hunger", 3);
        Assert.NotNull(BodySymptoms.Refusing(world, rafael, "hunger", Now(world)));
        int strong = 0;
        while (BodySymptoms.Intensity(world, rafael, "nausea", Now(world)) >= 80)
        {
            Assert.True(Level(world, rafael, "hunger") <= 3, $"comeu com enjoo forte, na hora {strong}");
            clock.Tick(world);
            Assert.True(++strong <= 6, "o enjoo forte não passou"); // vomitar alivia antes das quatro horas
        }

        Assert.True(strong > 0);
        double best = 0; // o melhor nível das três horas: comeu, e a fome volta a cair com o tempo
        for (int h = 0; h < 3; h++)
        {
            clock.Tick(world);
            best = Math.Max(best, Level(world, rafael, "hunger"));
        }

        Assert.True(best > 45, $"fome no máximo {best:0} nas três horas depois de o enjoo forte passar");
    }

    /// <summary>Com menos de um dia de comida para a casa, o tédio não segura a compra (a bexiga e o banho seguram); com comida para dias, segura.</summary>
    [Theory]
    [InlineData("fun", 3, false)]
    [InlineData("fun", 60, true)]
    [InlineData("bladder", 3, true)]
    [InlineData("hygiene", 3, true)]
    public void Boredom_does_not_hold_the_groceries_of_an_almost_empty_house(string need, int food, bool holds)
    {
        var (world, marina, _, home) = Hourly(9);
        Empty(home);
        home.Deposit(Food, food);
        Set(world, marina, need, 0);
        Assert.Equal(holds, ObjectUsage.HasCriticalNeed(world, marina, Now(world), Groceries.CriticalFirst(world, marina, Now(world))));
    }

    /// <summary>#694: o banho não segura a última compra antes do turno do caixa da noite, que volta com o mercado fechado; o vaso segura, e o banho segura a de quem volta com ele aberto ou tem comida para dias.</summary>
    [Theory]
    [InlineData("caixa", "hygiene", 3, false)]
    [InlineData("caixa", "bladder", 3, true)]
    [InlineData("caixa", "hygiene", 60, true)]
    [InlineData("vendas", "hygiene", 3, true)]
    public void The_bath_does_not_cost_the_night_cashier_the_last_run(string career, string need, int food, bool holds)
    {
        var (world, clock, marina, _, home) = Week(9);
        for (int hour = 0; hour < 48; hour++) clock.Tick(world); // o terceiro dia da semana é de turno nas duas carreiras
        world.CareersLedger().RemoveJob(marina.Id.Value);
        world.CareersLedger().AddJob(new() { Npc = marina.Id.Value, Career = career, Level = 0, Employer = world.Workplaces[0].Id.Value });
        Empty(home);
        home.Deposit(Food, food);
        foreach (string other in new[] { "hunger", "thirst", "bladder", "sleep", "hygiene", "social", "fun" }) Set(world, marina, other, other == need ? 0 : 80);
        Assert.Equal(holds, ObjectUsage.HasCriticalNeed(world, marina, Now(world), Groceries.CriticalFirst(world, marina, Now(world))));
    }

    /// <summary>Quem não tem fome vê a de quem está em casa.</summary>
    [Theory]
    [InlineData(20, true)]
    [InlineData(80, false)]
    public void A_hungry_mate_makes_the_empty_pantry_urgent(double mate, bool urgent)
    {
        var (world, marina, rafael, home) = Hourly(10);
        Empty(home);
        Set(world, rafael, "hunger", mate);
        Assert.Equal(urgent, Groceries.HungryAndEmpty(world, Groceries.RulesOf(world)!.Groceries!, marina, 0, Now(world)));
    }

    /// <summary>O socorro de quem passa mal de fome numa casa sem comida é a comida; com a despensa cheia, é ficar ao lado.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_would_kneel_by_the_hungry_fetches_food_when_there_is_none(bool empty)
    {
        var (world, marina, rafael, home) = Hourly(10);
        if (empty) Empty(home);
        else home.Deposit(Food, 40);
        Set(world, rafael, "hunger", 0);
        Assert.Equal(empty, Groceries.FetchesFor(world, Ctx(world), marina, rafael, Now(world)));
    }

    /// <summary>Quem não chega à pausa de comer acima da linha crítica come antes de sair; quem chega, não.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(12, true)]
    public void Who_would_starve_before_the_break_eats_at_the_door(double breakAfter, bool eats)
    {
        var (world, marina, _, home) = Hourly(9);
        home.Deposit(Food, 20);
        Set(world, marina, "hunger", 55);
        long now = Now(world);
        var job = new CareerJob { ArriveMs = now, WorkEndMs = now + 14 * WorldMillis.PerHour };
        MealsOut.Pack(world, Ctx(world), marina, job, [new("Almoço", breakAfter, [new("hunger", 30)])], now);
        Assert.Equal(eats, Level(world, marina, "hunger") > 80);
    }

    /// <summary>Com fome crítica no posto, quem tem dinheiro para um prato almoça, ainda que a casa conte com ele para a comida da semana.</summary>
    [Theory]
    [InlineData(5, true)]
    [InlineData(40, false)]
    public void Critical_hunger_at_work_buys_the_lunch_the_budget_would_hold(double hunger, bool buys)
    {
        var (world, marina, rafael, home) = Hourly(12);
        Empty(home);
        foreach (var npc in new[] { marina, rafael }) npc.TryDebitWallet(npc.Wallet);
        marina.CreditWallet(new Money(30));
        Set(world, marina, "hunger", hunger);
        Assert.Equal(buys, MealsOut.LunchGain(world, marina, new CareerJob(), 30, Now(world), Now(world)) > 0);
    }

    /// <summary>Em jejum e com a despensa vazia, as últimas moedas são da comida, não da consulta; quem paga as duas coisas vai.</summary>
    [Theory]
    [InlineData(55, false)]
    [InlineData(2000, true)]
    public void The_last_coins_of_a_starving_house_go_to_food_not_to_the_clinic(long coins, bool goes)
    {
        var (world, clock, marina, rafael, home) = Week(7);
        bool went = false;
        for (int h = 0; h < 72 && !went; h++) // três dias: o posto abre em ao menos um
        {
            clock.Tick(world);
            Empty(home);
            foreach (var npc in new[] { marina, rafael }) npc.TryDebitWallet(npc.Wallet);
            rafael.CreditWallet(new Money(coins));
            Set(world, rafael, "hunger", 5);
            went = Illness.SeeDoctor(world, Ctx(world), rafael, Now(world));
        }

        Assert.Equal(goes, went);
    }

    /// <summary>Na rua à toa, com fome e comida em casa, a pessoa volta para comer; sem fome, sem comida ou já em casa, não.</summary>
    [Theory]
    [InlineData(30, 20, true, true)]
    [InlineData(80, 20, true, false)]
    [InlineData(30, 0, true, false)]
    [InlineData(30, 20, false, false)]
    public void Hungry_and_idle_in_the_street_goes_home_to_eat(double hunger, int pantry, bool outside, bool returns)
    {
        var (world, marina, _, home) = Hourly(15);
        Empty(home);
        if (pantry > 0) home.Deposit(Food, pantry);
        if (outside)
        {
            marina.ExitBuilding();
            marina.MoveTo(new CellCoord(home.Location.X + 8, home.Location.Y), world.CurrentDate.TotalHours);
        }

        Set(world, marina, "hunger", hunger);
        Assert.Equal(returns, CriticalNeeds.HungryAwayFromPantry(world, marina, Now(world)));
    }

    /// <summary>A conta atrasada espera a comida do dia; paga quem tem para as duas, quem tem comida em casa e quem já recebeu o aviso de despejo.</summary>
    [Theory]
    [InlineData(70, 1, false, false)]
    [InlineData(2000, 1, false, true)]
    [InlineData(70, 40, false, true)]
    [InlineData(70, 1, true, true)]
    public void The_late_bill_waits_for_the_food_of_the_day(long coins, int pantry, bool warned, bool pays)
    {
        var (world, clock, marina, rafael, home) = Week(7);
        world.CareersLedger().Bills.RemoveAll(b => b.Household == home.Id.Value);
        var bill = new BillState { Household = home.Id.Value, Bill = "iptu", Open = 60, Fee = 6, EvictWarned = warned, DueMs = Now(world) - WorldMillis.PerHour, NextIssueDay = 1000 };
        world.CareersLedger().Bills.Add(bill);
        for (int h = 0; h < 24 && bill.Open > 0; h++)
        {
            Empty(home);
            home.Deposit(Food, pantry);
            foreach (var npc in new[] { marina, rafael }) npc.TryDebitWallet(npc.Wallet);
            rafael.CreditWallet(new Money(coins));
            clock.Tick(world);
        }

        Assert.Equal(pays, bill.Open == 0);
    }

    /// <summary>De pé há menos tempo do que leva a marmita: no passo de uma hora esses minutos não existem, e quem acorda na hora de sair leva o almoço.</summary>
    [Fact]
    public void Who_wakes_at_the_hour_of_leaving_still_takes_the_lunchbox()
    {
        int woke = 0;
        for (int hour = 5; hour <= 9; hour++)
        {
            var (world, marina, _, home) = Hourly(hour);
            long now = Now(world);
            if (now - Rhythm.AnchorMs(world, marina, now) >= 30 * 60_000L) continue;
            woke++;
            home.Deposit(Food, 20);
            var job = new CareerJob { ArriveMs = now, WorkEndMs = now + 8 * WorldMillis.PerHour };
            MealsOut.Pack(world, Ctx(world), marina, job, [new("Almoço", 4, [new("hunger", 30)])], now);
            Assert.True(job.Lunchbox > 0, $"{hour} h");
        }

        Assert.True(woke > 0, "ninguém acorda nessas horas");
    }

    /// <summary>Quem passou a hora à toa em casa com fome começa a se cuidar dentro dela; sem fome nem outra pressa, na hora cheia.</summary>
    [Theory]
    [InlineData(30, true)]
    [InlineData(90, false)]
    public void Hunger_does_not_wait_for_the_full_hour(double hunger, bool pressing)
    {
        var (world, marina, _, _) = Hourly(10);
        long now = Now(world);
        marina.SetCurrentActionAtMs(ActionType.Idle, now - WorldMillis.PerHour);
        Set(world, marina, "hunger", hunger);
        Assert.Equal(pressing, ObjectUsage.PressingSinceMs(world, marina, now) is not null);
    }

    /// <summary>Quem vende a manhã inteira na feira come da banca até passar a fome, pagando cada unidade.</summary>
    [Fact]
    public void Who_sells_at_the_fair_eats_until_not_hungry_and_pays()
    {
        var (world, fair, npc, home, trip) = Stall();
        Empty(home);
        npc.CreditWallet(new Money(5000));
        fair.Deposit(Food, 50, world.EconomyRules);
        long wallet = npc.Wallet.Amount, stock = fair.Stock.GetValueOrDefault(Food), price = fair.Prices.GetValueOrDefault(Food);
        FairSellers.Event(world, npc, trip, Now(world), "op");
        Assert.InRange(Level(world, npc, "hunger"), 45, 70);
        long eaten = stock - fair.Stock.GetValueOrDefault(Food);
        Assert.True(eaten > 1);
        Assert.Equal(eaten * price, wallet - npc.Wallet.Amount);
    }

    /// <summary>Com a banca vazia, quem vende come na pausa o que trouxe da despensa de casa, uma unidade; sem comida em casa, não come do nada.</summary>
    [Theory]
    [InlineData(10, true)]
    [InlineData(0, false)]
    public void At_an_empty_stall_the_seller_eats_what_came_from_home(int pantry, bool eats)
    {
        var (world, fair, npc, home, trip) = Stall();
        Empty(home);
        if (pantry > 0) home.Deposit(Food, pantry);
        if (fair.Stock.GetValueOrDefault(Food) is > 0 and var all) fair.Withdraw(Food, all);
        FairSellers.Event(world, npc, trip, Now(world), "op");
        Assert.Equal(eats, Level(world, npc, "hunger") > 45);
        Assert.Equal(eats ? pantry - 1 : 0, home.Stock.GetValueOrDefault(Food));
    }

    private static (WorldState World, Workplace Fair, Npc Seller, Household Home, OutingState Trip) Stall()
    {
        var (world, npc, _, home) = Hourly(10);
        var fair = world.Workplaces.First(w => FairGround.RuleOf(world, w)?.Sellers is { Snack: > 0 });
        Set(world, npc, "hunger", 5);
        long now = Now(world);
        var trip = new OutingState { Npc = npc.Id.Value, Item = FairSellers.Selling, Place = FairSellers.Selling, Store = fair.Id.Value, AtMs = now - WorldMillis.PerHour, StayMs = 4 * WorldMillis.PerHour };
        return (world, fair, npc, home, trip);
    }
}
