using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#349: a comida de fora. A casa escolhe onde comprar pelo preço e pela distância (o mercado do bairro, o supermercado longe e barato), vai à feira do sábado buscar o fresco, sai para comer quando não
/// há comida, tempo ou disposição para cozinhar, e o turno come da marmita (ou compra o almoço perto do trabalho). Tudo em dado; sem os blocos, o mundo é o de antes.</summary>
public class MealsOut349Tests
{
    private static readonly ResourceType Food = new(1), Meal = new(3);
    private const int Market = 5, Super = 6, Fair = 7, Snack = 8, Restaurant = 9;

    private sealed record Trip(long Ms, long House, long Npc, int Store, bool Big, bool AtFair, string? Meal, double Hunger, bool Driving);

    private sealed record Fortnight(WorldState World, List<Trip> Trips, double MinHunger, long Spent, long Eaten, long Wasted, bool AllAlive);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong, bool), Lazy<Fortnight>> Lived = new();

    /// <summary>14 dias do sandbox; <paramref name="before"/>: o controle, sem a #349.</summary>
    private static Fortnight Live14(ulong seed, bool before = false) => Lived.GetOrAdd((seed, before), k => new Lazy<Fortnight>(() =>
    {
        var run = Couple(body: false, 7, k.Item1, r =>
        {
            SandboxFixtures.WithoutNewShops(r); // #1534: o chão destas medidas é o mundo de antes das lojas novas, que também ocupam o sábado
            if (k.Item2) SandboxFixtures.WithoutMealsOut349(r);
        });
        var world = run.World;
        var trips = new List<Trip>();
        var seen = new HashSet<(long, long)>();
        double min = 100;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs) if (n.IsAlive) min = Math.Min(min, HomeLife.Value(w, n, "hunger", now) ?? 100);
            foreach (var h in w.Households)
                if (w.Food?.Of(h.Id.Value)?.Trip is { Delivery: false } t && seen.Add((h.Id.Value, t.AtMs)))
                    trips.Add(new Trip(now, h.Id.Value, t.Npc, w.FindWorkplace(new WorkplaceId(t.Store))!.LocationType.Id, t.Big, t.Fair, t.Meal, HomeLife.Value(w, w.FindNpc(new NpcId(t.Npc))!, "hunger", now) ?? 100, DailyCar.OnRoad(w, w.FindNpc(new NpcId(t.Npc))!)));
        });
        var books = world.Households.Select(h => world.Food?.Of(h.Id.Value)).OfType<HouseFood>().ToList();
        return new Fortnight(world, trips, min, books.Sum(b => b.BoughtCoins + b.MealsOutCoins), books.Sum(b => b.Eaten), books.Sum(b => b.Wasted), world.Npcs.All(n => n.IsAlive));
    })).Value;

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void In_fourteen_days_someone_eats_out_for_lack_of_food_or_time_and_the_houses_nearby_go_to_the_fair(ulong seed)
    {
        var life = Live14(seed);
        var world = life.World;
        Assert.Contains(life.Trips, t => t.Meal is MealsOut.Empty or MealsOut.NoTime);
        Assert.All(life.Trips.Where(t => t.Meal is not null), t => Assert.True(t.Store is Snack or Restaurant && t.Hunger < 71, $"comeu fora sem fome: {t}"));
        Assert.True(world.Households.Sum(h => world.Food?.Of(h.Id.Value)?.MealsOut ?? 0) > 0);

        var fair = life.Trips.Where(t => t.AtFair).ToList();
        Assert.True(fair.Select(t => t.House).Distinct().Count() >= 2, $"a feira entra na lista de mais de uma casa ({fair.Count})");
        Assert.All(fair, t =>
        {
            Assert.Equal(Fair, t.Store);
            Assert.Equal(5, t.Ms / (24L * WorldMillis.PerHour) % 7); // sábado
            Assert.InRange(t.Ms / WorldMillis.PerHour % 24, 6, 12);
        });
        Assert.All(fair.GroupBy(t => (t.House, t.Ms / (24L * WorldMillis.PerHour))), g => Assert.Single(g)); // uma ida por casa por feira
        Assert.DoesNotContain(life.Trips, t => t.Big && t.Store == Fair); // a compra da semana não é na feira (só vende o fresco)

        var runs = life.Trips.Where(t => t.Meal is null && !t.AtFair).ToList();
        Assert.Contains(runs, t => t.Store == Super && t.Big); // a lista grande paga a caminhada
        Assert.Contains(runs, t => t.Store == Market);
        Assert.DoesNotContain(runs, t => t.Store == Super && !t.Big && !t.Driving); // a passada pelo fresco não. #296: de carro (na chuva ou com a lista cheia) o supermercado fica perto; a pé, nenhuma em 48 sementes
        Assert.True(world.Households.Sum(h => world.Food?.Of(h.Id.Value)?.Lunchboxes ?? 0) > 20, "o turno come da marmita");
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void The_food_bill_waste_and_hunger_stay_with_the_world_before(ulong seed)
    {
        Fortnight before = Live14(seed, before: true), after = Live14(seed);
        string numbers = $"gasto {before.Spent}→{after.Spent}, comido {before.Eaten}→{after.Eaten}, lixo {before.Wasted}→{after.Wasted}, fome mínima {before.MinHunger:F0}→{after.MinHunger:F0}";
        Assert.True(after.AllAlive, numbers);
        Assert.True(after.Eaten > before.Eaten, "a marmita sai da despensa: " + numbers); // antes a pausa do turno alimentava de graça
        Assert.True(after.Spent <= before.Spent * 1.15, numbers);
        Assert.True(after.Wasted <= before.Wasted + 4, numbers);
        Assert.True(after.MinHunger >= 10, numbers);
    }

    [Fact]
    public void The_same_seed_lives_the_same_fortnight()
    {
        var again = Couple(body: false, 7, 11, r => SandboxFixtures.WithoutNewShops(r));
        Live(again, 14);
        Assert.Equal(WorldSnapshot.CanonicalHash(Live14(11).World), WorldSnapshot.CanonicalHash(again.World));
    }

    // ------------------------------------------------------------------------------------------------ cenas montadas

    private static (Run Run, Household Home, HouseFood Food) House(ulong seed = 275, int hour = 18, Action<JsonObject>? edit = null, bool body = false)
    {
        var run = Couple(body, hour, seed, edit);
        var home = run.World.FindHousehold(run.Marina.Household!.Value)!;
        return (run, home, FoodSpoilage.Open(run.World, home, run.World.CurrentDate.TotalMilliseconds)!);
    }

    private static void EmptyPantry(WorldState world, Household home)
    {
        foreach (var id in new[] { 1, 3, 4 })
        {
            var r = new ResourceType(id);
            if (home.Stock.GetValueOrDefault(r) is > 0 and var all) home.Withdraw(r, all);
        }
    }

    private static void SetHunger(WorldState world, Npc npc, double level) =>
        HomeLife.Add(world, npc, "hunger", level - (HomeLife.Value(world, npc, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0), world.CurrentDate.TotalMilliseconds);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static bool TryGo(WorldState world, Npc npc, Household home, HouseFood food) =>
        MealsOut.TryGo(world, Ctx(world), Groceries.RulesOf(world)!.Groceries!, npc, home, food, world.CurrentDate.TotalMilliseconds, woke: false);

    private static void RunUntil(Run run, Func<bool> done, int hours = 6)
    {
        long stop = run.World.CurrentDate.TotalMilliseconds + hours * (long)WorldMillis.PerHour;
        while (!done() && run.World.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
        Assert.True(done());
    }

    [Fact]
    public void With_no_food_at_home_the_hungry_pays_for_a_ready_meal_is_fed_at_once_and_brings_one_for_who_stayed()
    {
        var (run, home, food) = House();
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        EmptyPantry(world, home);
        SetHunger(world, marina, 30);
        SetHunger(world, rafael, 30);
        long wallet = marina.Wallet.Amount;
        Assert.True(TryGo(world, marina, home, food));
        Assert.Equal(MealsOut.Empty, food.Trip!.Meal);
        var store = world.FindWorkplace(new WorkplaceId(food.Trip.Store))!;
        long till = store.Treasury.Amount, stock = store.Stock[Meal], price = store.Prices[Meal];
        Assert.True(CareerWork.IsAway(world, marina));
        Assert.Equal("meal", CareerWork.ErrandOf(world, marina)!.Value.Kind);
        var trip = food.Trip;
        double before = HomeLife.Value(world, marina, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0;
        RunUntil(run, () => trip.Done);
        Assert.True((HomeLife.Value(world, marina, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0) > before + 30, "a refeição mata a fome na hora");
        Assert.Equal(1, trip.Carried); // a de Rafael, que ficou com fome
        Assert.Equal(wallet - 2 * price, marina.Wallet.Amount);
        Assert.Equal(till + 2 * price, store.Treasury.Amount);
        Assert.Equal(stock - 2, store.Stock[Meal]);
        Assert.Equal(1, food.MealsOut);
        RunUntil(run, () => food.Trip is null);
        Assert.False(CareerWork.IsAway(world, marina));
    }

    [Fact]
    public void It_costs_more_than_cooking_so_who_has_food_and_time_stays_home_and_the_penniless_does_not_go()
    {
        var (run, home, food) = House(hour: 18);
        var (world, marina) = (run.World, run.Marina);
        long raw = world.Workplaces.First(w => w.LocationType.Id == Market).Prices[Food];
        Assert.All(world.Workplaces.Where(w => w.LocationType.Id is Snack or Restaurant), w => Assert.True(w.Prices[Meal] > raw, "a refeição pronta custa mais do que cozinhar"));
        SetHunger(world, marina, 30);
        Assert.False(TryGo(world, marina, home, food)); // comida em casa, a noite livre e sem cansaço: cozinha
        EmptyPantry(world, home);
        SetHunger(world, marina, 90);
        Assert.False(TryGo(world, marina, home, food)); // sem fome não vai
        SetHunger(world, marina, 30);
        marina.TryDebitWallet(marina.Wallet);
        Assert.False(TryGo(world, marina, home, food));
    }

    [Fact]
    public void Too_tired_to_cook_goes_out_and_not_again_before_the_spacing()
    {
        var (run, home, food) = House(hour: 18);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        SetHunger(world, marina, 30);
        HomeLife.Add(world, marina, "sleep", 30 - (HomeLife.Value(world, marina, "sleep", now) ?? 0), now);
        if (home.Stock.GetValueOrDefault(Meal) is > 0 and var ready) home.Withdraw(Meal, ready);
        food.LastMealOutMs = Math.Max(1, now - WorldMillis.PerHour);
        Assert.False(TryGo(world, marina, home, food)); // já comeu fora há pouco
        food.LastMealOutMs = 0;
        Assert.True(TryGo(world, marina, home, food));
        Assert.Equal(MealsOut.Tired, food.Trip!.Meal);
    }

    [Fact]
    public void The_shift_eats_the_lunchbox_from_the_pantry_or_buys_lunch_or_goes_hungry()
    {
        var (run, home, food) = House(hour: 7);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        var job = world.Careers!.JobOf(marina.Id.Value)!;
        long units = home.Stock.GetValueOrDefault(Food) + home.Stock.GetValueOrDefault(Meal);
        var breaks = CareerWork.CatalogOf(world)!.Careers.Single(c => c.Id == job.Career).Levels[job.Level].Breaks;
        MealsOut.Pack(world, Ctx(world), marina, job, breaks, now + 2 * WorldMillis.PerHour);
        Assert.True(job.Lunchbox > 0);
        Assert.Equal(1, food.Lunchboxes);
        Assert.Equal(units - 1, home.Stock.GetValueOrDefault(Food) + home.Stock.GetValueOrDefault(Meal));
        Assert.InRange(MealsOut.AtBreak(world, marina, job, now + 5 * WorldMillis.PerHour, now), 0.5, 1);
        Assert.Equal(0, job.Lunchbox); // comida uma vez só

        EmptyPantry(world, home);
        MealsOut.Pack(world, Ctx(world), marina, job, breaks, now + 2 * WorldMillis.PerHour);
        Assert.Equal(0, job.Lunchbox); // sem comida em casa, sem marmita
        long wallet = marina.Wallet.Amount;
        Assert.Equal(1, MealsOut.AtBreak(world, marina, job, now + 5 * WorldMillis.PerHour, now)); // compra o almoço
        Assert.Equal(1, food.LunchesBought);
        Assert.Equal(wallet - 9, marina.Wallet.Amount); // o mais barato aberto: a lanchonete

        marina.TryDebitWallet(marina.Wallet);
        Assert.Equal(0, MealsOut.AtBreak(world, marina, job, now + 5 * WorldMillis.PerHour, now)); // sem dinheiro, a pausa não mata a fome
        Assert.Equal(1, food.LunchesMissed);
    }

    [Fact]
    public void The_fair_is_cheaper_and_fresher_than_the_market()
    {
        var (run, _, _) = House();
        var g = Groceries.RulesOf(run.World)!.Groceries!;
        var fair = g.Stores!.Single(s => s.Fair is not null);
        Assert.True(fair.ShelfWear < g.ShelfWear, "o fresco da feira viveu menos na prateleira");
        Assert.True(run.World.Workplaces.Single(w => w.LocationType.Id == Fair).Prices[Food] < run.World.Workplaces.Single(w => w.LocationType.Id == Market).Prices[Food]);
    }

    [Fact]
    public void The_player_goes_to_the_fair_and_eats_out_by_the_same_rules()
    {
        var (run, home, food) = House(hour: 18, body: true);
        var (world, marina) = (run.World, run.Marina);
        var uses = PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind).Uses!;
        Assert.DoesNotContain(uses, u => u.Id == PlayerInteractions.StorePrefix + Fair); // segunda à noite não há feira
        Assert.Contains(uses, u => u.Id == PlayerInteractions.StorePrefix + Super);
        var eat = uses.Single(u => u.Id == PlayerInteractions.EatOutPrefix + Snack);
        Assert.Contains("Lanchonete", eat.Name);
        var closed = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.StorePrefix + Fair);
        Assert.False(closed.IsSuccess);
        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, eat.Id);
        Assert.True(went.IsSuccess, went.Error);
        Assert.Equal(MealsOut.Ordered, food.Trip!.Meal);
        var trip = food.Trip;
        RunUntil(run, () => trip.Done);
        Assert.Equal(1, food.MealsOut);
    }

    /// <summary>#836: com pouco dinheiro a oferta diz o custo de todos e avisa; com folga, só o custo; e a ida continua permitida.</summary>
    [Fact]
    public void The_player_reads_what_eating_out_costs_and_when_it_takes_the_food_money()
    {
        var (run, home, food) = House(hour: 18, body: true);
        var (world, marina) = (run.World, run.Marina);
        long meal = world.Workplaces.Single(w => w.LocationType.Id == Snack).Prices[Meal];
        SetHunger(world, run.Rafael, 20);
        Assert.True(CriticalNeeds.AtHomeNow(world, run.Rafael));
        foreach (var n in new[] { marina, run.Rafael }) n.TryDebitWallet(n.Wallet);
        string Label() => PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind).Uses!.Single(u => u.Id == PlayerInteractions.EatOutPrefix + Snack).Name;

        marina.CreditWallet(new Money(100_000));
        Assert.Contains($"{2 * meal} moedas para 2 pessoas, ", Label());
        Assert.DoesNotContain("renda", Label());
        marina.TryDebitWallet(marina.Wallet);
        marina.CreditWallet(new Money(meal * 2)); // o bastante para as duas refeições e mais nada
        Assert.Contains($"{2 * meal} moedas para 2 pessoas; o que sobra não paga a comida", Label());
        marina.TryDebitWallet(new Money(meal));
        Assert.Contains($"({meal} moedas; o que sobra", Label()); // só dá para a dela
        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.EatOutPrefix + Snack);
        Assert.True(went.IsSuccess, went.Error);
        Assert.Equal(MealsOut.Ordered, food.Trip!.Meal);
    }

    /// <summary>A Dona Lúcia (a renda dela é a aposentadoria) com fome e a casa vazia: o dinheiro da comida até a renda fica para o mercado; só com uma refeição a mais na carteira ela come fora.</summary>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public void Whoever_is_short_of_money_buys_days_of_food_and_does_not_spend_it_on_one_meal(long spare, bool eatsOut)
    {
        var b = Shortfall360Tests.Penniless();
        var world = b.Run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var g = Groceries.RulesOf(world)!.Groceries!;
        double days = Shortfall.IncomeInDays(world, b.Home, now)!.Value;
        long food = (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, b.Home, days, Shortfall.RulesOf(world)!.UntilIncome!.ExtraDays, now) - 1e-9) * Groceries.FreshPrice(world, g);
        long meal = world.Workplaces.Single(w => w.LocationType.Id == Snack).Prices[Meal];
        b.Lucia.CreditWallet(new Money(food + meal + spare));
        b.Lucia.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        SetHunger(world, b.Lucia, 60);
        Assert.True(food > 0 && Groceries.Shop(world, Shortfall360Tests.Ctx(world), b.Lucia, now));
        Assert.Equal(eatsOut ? MealsOut.Empty : null, b.House.Trip!.Meal);
    }

    [Fact]
    public void The_fair_has_a_stall_in_the_square_only_while_it_is_open_and_the_places_off_the_map_never_do()
    {
        var (run, _, _) = House(hour: 8);
        var world = run.World;
        Workplace At(int type) => world.Workplaces.Single(w => w.LocationType.Id == type);
        Assert.False(Groceries.HasStallNow(world, At(Fair))); // segunda
        while (world.CurrentDate.TotalMilliseconds < (5 * 24 + 8) * (long)WorldMillis.PerHour) run.Host.Cycle(run.Service);
        Assert.True(Groceries.HasStallNow(world, At(Fair))); // sábado às 8h
        Assert.True(Groceries.HasStallNow(world, At(Market)));
        Assert.All(new[] { Super, Snack, Restaurant }, t => Assert.False(Groceries.HasStallNow(world, At(t))));
    }

    // ------------------------------------------------------------------------------------------------ o dinheiro da comida, a criança, o doente e o jogador

    /// <summary>A casa do casal com uma filha de 8 anos.</summary>
    private static void WithChild(JsonObject root)
    {
        var members = root["AuthoredHouseholds"]![0]!["Members"]!.AsArray();
        var bia = members[1]!.DeepClone().AsObject();
        (bia["Name"], bia["Sex"], bia["AgeYears"]) = ("Bia", "Female", 8);
        foreach (var key in new[] { "Spouse", "Workplace", "Skills" }) bia.Remove(key);
        members.Add(bia);
    }

    /// <summary>A carteira da casa com a comida até a renda e <paramref name="meals"/> refeições da lanchonete.</summary>
    private static void PayFor(WorldState world, Household home, Npc buyer, int meals)
    {
        foreach (var id in home.Members) { var n = world.FindNpc(id)!; n.TryDebitWallet(n.Wallet); }
        long now = world.CurrentDate.TotalMilliseconds;
        var g = Groceries.RulesOf(world)!.Groceries!;
        long food = (long)Math.Ceiling(IncomeBudget.FoodUntil(world, g, home, Shortfall.IncomeInDays(world, home, now) ?? 1, Shortfall.RulesOf(world)!.UntilIncome!.ExtraDays, now) - 1e-9) * Groceries.FreshPrice(world, g);
        buyer.CreditWallet(new Money(food + meals * world.Workplaces.Single(w => w.LocationType.Id == Snack).Prices[Meal]));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    public void When_the_money_does_not_cover_everyone_the_child_eats_first_and_the_food_until_the_income_stays_in_the_wallet(int meals, int brought)
    {
        var (run, home, food) = House(edit: WithChild);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var bia = world.Npcs.Single(n => n.Name == "Bia");
        EmptyPantry(world, home);
        SetHunger(world, marina, 30);
        SetHunger(world, rafael, 15); // com mais fome que ela
        SetHunger(world, bia, 40);
        PayFor(world, home, marina, meals);
        Assert.True(TryGo(world, marina, home, food));
        var trip = food.Trip!;
        Assert.Equal(Snack, world.FindWorkplace(new WorkplaceId(trip.Store))!.LocationType.Id);
        RunUntil(run, () => trip.Done);
        Assert.Equal(brought, trip.Carried);
        if (brought == 0) return;
        Assert.Equal(brought == 1 ? [bia.Id.Value] : null, trip.For?.ToArray());
        RunUntil(run, () => food.Trip is null);
        long now = world.CurrentDate.TotalMilliseconds;
        if (brought == 1)
        {
            Assert.Equal(0, FoodSpoilage.Usable(world, rafael, home, Meal.Id, now)); // guardada para a criança: o pai não come a refeição dela
            Assert.Equal(1, FoodSpoilage.Usable(world, bia, home, Meal.Id, now));
            Assert.Equal(1, FoodSpoilage.Usable(world, rafael, home, Meal.Id, now + 121 * 60_000L)); // passado o prazo do dado, é de quem quiser
        }

        double before = HomeLife.Value(world, bia, "hunger", now) ?? 0;
        RunUntil(run, () => (HomeLife.Value(world, bia, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0) > before + 20, hours: 2); // e ela come a refeição que veio
    }

    [Fact]
    public void The_sick_one_does_not_go_and_eats_what_is_brought_unless_nauseous()
    {
        foreach (bool nausea in new[] { false, true })
        {
            var (run, home, food) = House();
            var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
            long now = world.CurrentDate.TotalMilliseconds;
            Assert.True(BodySymptoms.Start(world, rafael, new LivingWorld.Domain.Objects.SymptomCause("test-sick", [new(nausea ? "nausea" : "weakness", 100)], RiseMin: 0, HoldMin: 600, FallMin: 60), now));
            EmptyPantry(world, home);
            SetHunger(world, marina, 30);
            SetHunger(world, rafael, nausea ? 45 : 20); // #837: abaixo do piso do dado a fome vence o enjoo
            if (!nausea) Assert.False(TryGo(world, rafael, home, food)); // de cama, não sai
            Assert.True(TryGo(world, marina, home, food));
            var trip = food.Trip!;
            RunUntil(run, () => trip.Done);
            Assert.Equal(nausea ? 0 : 1, trip.Carried); // o enjoado recusa a comida: não se compra para estragar
        }
    }

    /// <summary>A refeição guardada para a filha não trava a mesa do pai: ele come da despensa ou cozinha a dele, também no lanche de antes de deitar, e a dela segue guardada.</summary>
    [Theory]
    [InlineData(18)]
    [InlineData(23)]
    public void The_meal_kept_for_the_child_does_not_stop_the_others_from_eating_what_is_in_the_pantry(int hour)
    {
        var (run, home, food) = House(hour: hour, edit: WithChild);
        var (world, rafael) = (run.World, run.Rafael);
        var bia = world.Npcs.Single(n => n.Name == "Bia");
        long now = world.CurrentDate.TotalMilliseconds;
        EmptyPantry(world, home);
        FoodSpoilage.Stash(world, home, Food.Id, 6, 12, freshOnly: true, 2, now);
        FoodSpoilage.Stash(world, home, Meal.Id, 1, 9, freshOnly: true, 2, now);
        food.Held = [new MealHeld(bia.Id.Value, now + 120 * 60_000L)];
        Assert.Equal(hour == 23, Rhythm.WantsBed(world, rafael, now));
        var uses = world.ObjectCatalog!.Objects.SelectMany(o => o.Uses ?? []).Where(u => u.Consumes?.Any(c => c.Resource == Food.Id) == true).ToList();
        Assert.Contains(uses, u => u.Produces is null);
        Assert.Contains(uses, u => u.Produces is not null);
        Assert.All(uses, u => Assert.Null(ObjectUsage.Shortage(world, rafael, u)));
        Assert.Contains(uses, u => FoodSpoilage.Served(world, bia, u, now).Consumes!.Any(c => c.Resource == Meal.Id)); // a dela vai no prato dela
        if (hour == 23) return;
        SetHunger(world, bia, 100);
        SetHunger(world, run.Marina, 100);
        SetHunger(world, rafael, 25);
        RunUntil(run, () => (HomeLife.Value(world, rafael, "hunger", world.CurrentDate.TotalMilliseconds) ?? 0) > 60, hours: 2);
        Assert.Contains(food.Held ?? [], h => h.Npc == bia.Id.Value);
        Assert.True(home.Stock.GetValueOrDefault(Meal) >= 1);
    }

    /// <summary>Sábado de manhã, a feira aberta e a Marina livre em casa, com comida até a renda e dinheiro só para parte da lista da feira.</summary>
    private static (Run Run, Household Home, HouseFood Food) SaturdayShort(bool body, double days)
    {
        var (run, home, food) = House(hour: 8, body: body, edit: root =>
        {
            // #1027: vende quem não tem emprego. Com a chance de todos, nesta semente era a própria Marina quem vendia, e ela só voltava com a feira já fechada
            var sellers = SandboxFixtures.Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(x => x!["fair"]).First(f => f is not null)!["sellers"]!;
            (sellers["chance"], sellers["jobless"]) = (0.0, 1.0);
        });
        var world = run.World;
        RunUntil(run, () => world.CurrentDate.TotalMilliseconds >= (5 * 24 + 8) * (long)WorldMillis.PerHour && food.Trip is null && CriticalNeeds.AtHomeNow(world, run.Marina) && !CareerWork.IsAway(world, run.Marina), hours: 200);
        long now = world.CurrentDate.TotalMilliseconds, price = world.Workplaces.Single(w => w.LocationType.Id == Fair).Prices[Food];
        EmptyPantry(world, home);
        food.FairDay = 0;
        food.LastRunMs = 0;
        var g = Groceries.RulesOf(world)!.Groceries!;
        FoodSpoilage.Stash(world, home, Food.Id, (long)Math.Ceiling(days * Groceries.PerDay(g, home)), 8, freshOnly: true, 2, now);
        foreach (var id in home.Members) { var n = world.FindNpc(id)!; n.TryDebitWallet(n.Wallet); SetHunger(world, n, 90); }
        long list = Groceries.StoreOffers(world, run.Marina, now).Single(o => o.Type == Fair).List;
        run.Marina.CreditWallet(new Money(price * (list * 2 / 3)));
        return (run, home, food);
    }

    [Fact]
    public void The_player_who_chooses_a_store_brings_what_the_wallet_pays_even_with_food_until_the_income()
    {
        var (run, home, food) = SaturdayShort(body: true, days: 2);
        var (world, marina) = (run.World, run.Marina);
        long wallet = marina.Wallet.Amount;
        var went = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.StorePrefix + Fair);
        Assert.True(went.IsSuccess, went.Error);
        var trip = food.Trip!;
        Assert.True(trip.Units > 0); // a lista da casa vale como pedido
        RunUntil(run, () => trip.Done);
        Assert.InRange(trip.Carried, 1, trip.Units);
        Assert.True(marina.Wallet.Amount < wallet && marina.Wallet.Amount >= 0);
    }

    /// <summary>A mesma manhã de sábado, com e sem dinheiro: sem ele ninguém sai para a feira (nem ela conta como feita); com ele, vão.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(500, true)]
    public void Nobody_walks_to_the_fair_to_come_back_with_nothing_when_the_food_lasts_until_the_income(long extra, bool goes)
    {
        var (run, _, food) = SaturdayShort(body: false, days: 1.5);
        run.Marina.CreditWallet(new Money(extra));
        RunUntil(run, () => food.FairDay != 0 || run.World.CurrentDate.TotalMilliseconds >= (5 * 24 + 13) * (long)WorldMillis.PerHour, hours: 8);
        Assert.Equal(goes, food.FairDay != 0);
        Assert.Equal(goes, food.Trip is { Fair: true });
    }

    [Fact]
    public void The_lunch_of_the_shift_leaves_the_food_money_of_the_house_alone()
    {
        var (run, home, food) = House(hour: 7);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds, noon = now + 5 * WorldMillis.PerHour;
        EmptyPantry(world, home);
        PayFor(world, home, marina, meals: 1);
        marina.TryDebitWallet(new Money(3 * Groceries.FreshPrice(world, Groceries.RulesOf(world)!.Groceries!))); // falta dinheiro para a comida de casa e o almoço
        Assert.True(marina.Wallet.Amount >= 9, "a carteira paga a refeição");
        Assert.Equal(0, MealsOut.AtBreak(world, marina, null, noon, now));
        Assert.Equal((1, 0), ((int)food.LunchesMissed, (int)food.LunchesBought));
        marina.CreditWallet(new Money(200));
        Assert.Equal(1, MealsOut.AtBreak(world, marina, null, noon, now));
    }

    /// <summary>#1505: uma casa de comida de verdade (com prédio) a <paramref name="far"/> células do corpo, e a casa com comida a 444.</summary>
    private static (WorldState World, Npc Body, Workplace Diner) Town(int far, int hour = 12, long wallet = 200, int type = Snack, bool away = false)
    {
        var (run, home, _) = House(hour: hour, body: true);
        var (world, body) = (run.World, run.Marina);
        if (!away) home.Deposit(new ResourceType(Food.Id), 20);
        if (body.Wallet.Amount > wallet) body.TryDebitWallet(new Money(body.Wallet.Amount - wallet)); else body.CreditWallet(new Money(wallet - body.Wallet.Amount));
        SetHunger(world, body, 10);
        var diner = world.Workplaces.Single(w => w.LocationType.Id == type);
        var at = PlayerGround.PoseOf(world, body);
        var shelf = HomeStorage.Of(world, home)?.Cell ?? home.Location;
        int gone = away ? 600 : 60; // longe de casa, a banca da cidade dele também fica longe
        var built = new Workplace(world.NextWorkplaceIdAndAdvance(), diner.LocationType, new CellCoord(shelf.X + gone + far, shelf.Y), 2, [], new Dictionary<ResourceType, long>(diner.Stock), new Money(0),
            new Dictionary<ResourceType, long>(diner.Prices), away ? new CityId(new Guid("00000000-0000-0000-0000-000000000099")) : body.City, building: world.Buildings.First().Id);
        world.AddWorkplace(built);
        Players.PlayerControlTests.Place(world, body, new CellCoord(shelf.X + gone, shelf.Y));
        Assert.NotEqual(at, PlayerGround.PoseOf(world, body));
        return (world, body, built);
    }

    private static GoalStep Hungry(WorldState world, Npc body) => PlayerGoals.Of(world, body).Single(g => g.Kind == "need.hunger").Step!;

    [Fact]
    public void The_hungry_player_is_sent_to_the_nearest_open_place_and_home_when_it_pays_off()
    {
        var near = Town(far: 4);
        Assert.Equal((near.Diner.Location.X, near.Diner.Location.Y), (Hungry(near.World, near.Body).X, Hungry(near.World, near.Body).Y));
        var poor = Town(far: 4, wallet: 30); // a refeição levaria metade da carteira: a despensa, de graça, compensa
        Assert.Equal("Despensa de casa", Hungry(poor.World, poor.Body).Label);
        var shut = Town(far: 4, hour: 4);
        Assert.Equal("Despensa de casa", Hungry(shut.World, shut.Body).Label);
        var sunday = Town(far: 4, type: Restaurant); // o mundo começa num domingo, o dia em que o restaurante não abre
        Assert.Equal("Despensa de casa", Hungry(sunday.World, sunday.Body).Label);
        var far = Town(far: 50); // a casa está a 60: perto o bastante para a comida de graça
        Assert.Equal("Despensa de casa", Hungry(far.World, far.Body).Label);
    }

    [Fact]
    public void A_diner_of_another_city_only_counts_when_it_is_a_walk_away()
    {
        var beside = Town(far: 100, away: true);
        Assert.Equal(beside.Diner.Location.X, Hungry(beside.World, beside.Body).X);
        var distant = Town(far: 130, away: true);
        Assert.NotEqual(distant.Diner.Location.X, Hungry(distant.World, distant.Body).X);
    }

    [Fact]
    public void At_the_counter_the_player_eats_there_and_then()
    {
        var (world, body, diner) = Town(far: 1);
        var step = Hungry(world, body);
        Assert.Equal(("interact", "eatery", "eat"), (step.Command, step.Kind, step.Verb));
        long wallet = body.Wallet.Amount, till = diner.Treasury.Amount, meals = diner.Stock.Values.Sum();
        var done = PlayerInteractions.Interact(world, Ctx(world), body, "eatery", diner.Id.Value, "eat", null, null);
        Assert.True(done.IsSuccess, done.Error);
        long paid = wallet - body.Wallet.Amount;
        Assert.True(paid > 0 && diner.Treasury.Amount - till == paid && diner.Stock.Values.Sum() == meals - 1);
        Assert.InRange(HomeLife.Value(world, body, "hunger", world.CurrentDate.TotalMilliseconds)!.Value, 50, 60);
    }

    [Fact]
    public void The_goal_never_sends_the_player_to_a_stall_that_is_not_there()
    {
        foreach (bool saturday in new[] { false, true })
        {
            var (run, home, _) = House(hour: 8, body: true);
            var (world, marina) = (run.World, run.Marina);
            while (saturday && world.CurrentDate.TotalMilliseconds < (5 * 24 + 8) * (long)WorldMillis.PerHour) run.Host.Cycle(run.Service);
            EmptyPantry(world, home);
            if (marina.Wallet.Amount < 50) marina.CreditWallet(new Money(50));
            SetHunger(world, marina, 10);
            var step = PlayerGoals.Of(world, marina).Single(g => g.Kind == "need.hunger").Step!;
            Assert.Equal("Banca com comida", step.Label);
            var there = world.Workplaces.Where(w => w.Location == new CellCoord(step.X, step.Y) && w.Prices.ContainsKey(Food)).ToList();
            Assert.Contains(there, w => Groceries.HasStallNow(world, w));
            var fair = world.Workplaces.Single(w => w.LocationType.Id == Fair);
            Assert.Equal(saturday, Groceries.HasStallNow(world, fair));
        }
    }

    /// <summary>A barraca da feira se encosta na parede de um prédio: quem está do lado de dentro, a uma célula dela, não compra através da parede; do lado de fora, sim.</summary>
    [Fact]
    public void A_fair_stall_against_the_wall_is_not_offered_to_who_is_inside()
    {
        var (run, _, _) = House(hour: 8, body: true);
        var (world, marina) = (run.World, run.Marina);
        var fair = world.Workplaces.Single(w => w.LocationType.Id == Fair);
        RunUntil(run, () => Groceries.HasStallNow(world, fair) && FairGround.StallsOf(world, fair).Count > 0, hours: 200);
        bool Offered() => PlayerInteractions.Offers(world, marina).Any(o => o.Kind == "stall" && o.Id == fair.Id.Value);
        int walls = 0;
        foreach (var stall in FairGround.StallsOf(world, fair).ToList())
        {
            marina.MoveTo(stall.Cell, world.CurrentDate.TotalHours);
            Assert.True(Offered(), $"na frente da barraca {stall.Cell} dá para comprar");
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var inside = new CellCoord(stall.Cell.X + dx, stall.Cell.Y + dy);
                    if (PlayerGround.BuildingIdAt(world, inside) is null) continue;
                    marina.MoveTo(inside, world.CurrentDate.TotalHours);
                    Assert.Equal(inside, PlayerGround.PoseOf(world, marina));
                    Assert.False(Offered(), $"de dentro do prédio, em {inside}, a barraca {stall.Cell} foi oferecida através da parede");
                    walls++;
                }
        }

        Assert.True(walls > 0, "nenhuma barraca encostada numa parede: o teste não provou nada");
    }

    [Fact]
    public void The_player_without_money_is_told_before_the_walk_and_the_wheel_hides_what_does_not_fit_before_the_shift()
    {
        var (run, home, food) = House(hour: 18, body: true);
        var (world, marina) = (run.World, run.Marina);
        IReadOnlyList<string> Places() => PlayerInteractions.Offers(world, marina).Single(o => o.Kind == PlayerInteractions.ErrandsKind).Uses!.Select(u => u.Id)
            .Where(id => id.StartsWith(PlayerInteractions.StorePrefix, StringComparison.Ordinal) || id.StartsWith(PlayerInteractions.EatOutPrefix, StringComparison.Ordinal)).ToList();
        marina.TryDebitWallet(marina.Wallet);
        var broke = PlayerInteractions.Interact(world, Ctx(world), marina, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.StorePrefix + Super);
        Assert.Contains("falta dinheiro", broke.Error);
        Assert.Null(food.Trip); // recusada antes da caminhada
        Assert.NotEmpty(Places());

        // a mesma roda com o turno a 20 min: nada que não caiba antes dele
        var (morning, _, _) = House(hour: 7, body: true);
        (world, marina) = (morning.World, morning.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        var next = HomePlan.NextCommitment(world, marina, now)!.Value;
        while (next.Leave - world.CurrentDate.TotalMilliseconds > 20 * 60_000L) morning.Host.Cycle(morning.Service);
        Assert.False(CareerWork.IsAway(world, marina));
        Assert.Empty(Places());
    }

    /// <summary>Sem os blocos da #349 o mundo não guarda nada dela: os campos novos não aparecem no retrato (conferido contra a <c>main</c> no PR: em 3 dias só diferem os textos e os lugares do catálogo) e com eles aparecem.</summary>
    [Fact]
    public void Without_the_blocks_the_snapshot_has_none_of_the_new_fields()
    {
        string[] fields = ["MealsOut", "MealsOutCoins", "LastMealOutMs", "Lunchboxes", "LunchesBought", "LunchesMissed", "Lunchbox", "FairDay", "FairRuns", "Meal", "Fair", "Held", "EarlyHours", "Stores", "NoBuilding", "MinuteCost", "ShelfWear"];
        string Json(Fortnight f) => WorldSnapshot.Serialize(f.World);
        string before = Json(Live14(11, before: true)), after = Json(Live14(11));
        Assert.All(fields, f => Assert.DoesNotContain($"\"{f}\":", before));
        Assert.Contains("\"MealsOut\":", after);
        Assert.Contains("\"Lunchboxes\":", after);
    }

    /// <summary>O mundo gravado antes da #349 (sem os campos dela no JSON) reabre e se grava igual, byte por byte: o hash canônico é o mesmo e o jogo salvo não é recusado.</summary>
    [Fact]
    public void A_world_saved_before_the_issue_reopens_to_the_same_canonical_hash()
    {
        var world = Couple(body: false, 7, 11).World;
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved) > 0); // o sandbox entregue os tem
        string before = saved.ToJsonString();
        var reopened = WorldSnapshot.Deserialize(before);
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(reopened))));

        static int Strip(JsonNode? node)
        {
            int removed = 0;
            if (node is JsonObject o)
            {
                foreach (var field in new[] { "EarlyHours", "Stores", "NoBuilding", "MinuteCost", "ShelfWear", "MealsOut", "Lunchbox" }) if (o.Remove(field)) removed++;
                foreach (var (_, child) in o.ToList()) removed += Strip(child);
            }
            else if (node is JsonArray a)
                foreach (var child in a) removed += Strip(child);
            return removed;
        }
    }

    // ------------------------------------------------------------------------------------------------ o dado

    [Theory]
    [InlineData(6, 12, true)] // vence em 6 h: já faz a grande
    [InlineData(20, 12, false)] // ainda falta: só a rápida
    [InlineData(6, 0, false)] // controle, sem o dado: a rápida agora e a grande logo depois (a casa do Seu Tomás, semente 11, às 19:40 e às 20:05)
    public void Who_goes_out_for_fresh_food_hours_before_the_weekly_shopping_does_the_weekly_one(int hoursLeft, int earlyHours, bool big)
    {
        var (run, home, food) = House(hour: 15, edit: root => SandboxFixtures.Shopping349(root)["groceries"]!["big"]!["earlyHours"] = earlyHours);
        long now = run.World.CurrentDate.TotalMilliseconds;
        var rules = Groceries.RulesOf(run.World)!.Groceries!;
        EmptyPantry(run.World, home);
        home.Deposit(Food, 20); // três dias de mantimentos, e nada fresco: a rápida é devida
        food.Lots.Clear();
        run.World.FoodChanged();
        Assert.InRange(Groceries.DaysOf(run.World, rules, home, now), rules.Big.BelowDays, rules.Big.TargetDays - 1.01);
        food.SinceMs = now - (long)(rules.Big.EveryDays * 24 - hoursLeft) * WorldMillis.PerHour;
        run.Marina.CreditWallet(new Money(500));
        run.Marina.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        SetHunger(run.World, run.Marina, 90);
        Assert.True(Groceries.Shop(run.World, Ctx(run.World), run.Marina, now));
        Assert.Equal((big, false), (food.Trip!.Big, food.Trip.Fair));
    }

    [Theory]
    [InlineData("groceries.big.earlyHours", 99)]
    [InlineData("groceries.stores[0].walkMin", -1)]
    [InlineData("groceries.stores[0].locationType", 5)]
    [InlineData("groceries.stores[1].fair.targetDays", 1)]
    [InlineData("groceries.stores[1].fair.stalls", -1)]
    [InlineData("groceries.minuteCost", -1)]
    [InlineData("mealsOut.resource", 999)]
    [InlineData("mealsOut.choresWait", 3)]
    [InlineData("mealsOut.takeawayHoldMin", -1)]
    [InlineData("mealsOut.places[0].stayMin", 0)]
    [InlineData("mealsOut.places[0].gains[0].need", "vento")]
    [InlineData("mealsOut.lunch.box[0].share", 2)]
    public void A_wrong_value_is_refused_with_the_path_of_the_field(string path, object value)
    {
        var root = SandboxFixtures.Parse();
        JsonNode at = SandboxFixtures.Shopping349(root);
        var parts = path.Replace("[", ".[").Split('.');
        foreach (var part in parts[..^1]) at = part[0] == '[' ? at[int.Parse(part[1..^1])]! : at[part]!;
        at[parts[^1]] = value is int n ? JsonValue.Create(n) : JsonValue.Create((string)value);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Shopping." + path, loaded.Error);
    }

    [Fact]
    public void A_place_without_a_building_takes_no_workers()
    {
        var root = SandboxFixtures.Parse();
        root["Workplaces"]!.AsArray().Single(w => (int)w!["LocationTypeId"]! == Fair)!["MaxVacancies"] = 1;
        Assert.Contains("NoBuilding", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
        var hired = SandboxFixtures.Parse();
        hired["AuthoredHouseholds"]![1]!["Members"]![0]!["Workplace"] = 5; // a feira
        Assert.Contains("NoBuilding", ScenarioLoaderV2.LoadWorld(hired.ToJsonString()).Error);
        var world = Couple(false).World;
        Assert.All(world.Workplaces.Where(w => w.LocationType.Id is >= Super and <= Restaurant), w => Assert.Null(w.Building));
    }
}
