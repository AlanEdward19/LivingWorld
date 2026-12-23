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
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#349: a comida de fora. A casa escolhe onde comprar pelo preço e pela distância (o mercado do bairro, o supermercado longe e barato), vai à feira do sábado buscar o fresco, sai para comer quando não
/// há comida, tempo ou disposição para cozinhar, e o turno come da marmita (ou compra o almoço perto do trabalho). Tudo em dado; sem os blocos, o mundo é o de antes.</summary>
public class MealsOut349Tests
{
    private static readonly ResourceType Food = new(1), Meal = new(3);
    private const int Market = 5, Super = 6, Fair = 7, Snack = 8, Restaurant = 9;

    private sealed record Trip(long Ms, long House, long Npc, int Store, bool Big, bool AtFair, string? Meal, double Hunger);

    private sealed record Fortnight(WorldState World, List<Trip> Trips, double MinHunger, long Spent, long Eaten, long Wasted, bool AllAlive);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(ulong, bool), Lazy<Fortnight>> Lived = new();

    /// <summary>14 dias do sandbox; <paramref name="before"/>: o controle, sem a #349.</summary>
    private static Fortnight Live14(ulong seed, bool before = false) => Lived.GetOrAdd((seed, before), k => new Lazy<Fortnight>(() =>
    {
        var run = Couple(body: false, 7, k.Item1, k.Item2 ? r => SandboxFixtures.WithoutMealsOut349(r) : null);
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
                    trips.Add(new Trip(now, h.Id.Value, t.Npc, w.FindWorkplace(new WorkplaceId(t.Store))!.LocationType.Id, t.Big, t.Fair, t.Meal, HomeLife.Value(w, w.FindNpc(new NpcId(t.Npc))!, "hunger", now) ?? 100));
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
        Assert.DoesNotContain(runs, t => t.Store == Super && !t.Big); // a passada pelo fresco não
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
        var again = Couple(body: false, 7, 11);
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

    // ------------------------------------------------------------------------------------------------ o dado

    [Theory]
    [InlineData("groceries.stores[0].walkMin", -1)]
    [InlineData("groceries.stores[0].locationType", 5)]
    [InlineData("groceries.stores[1].fair.targetDays", 1)]
    [InlineData("groceries.minuteCost", -1)]
    [InlineData("mealsOut.resource", 999)]
    [InlineData("mealsOut.choresWait", 3)]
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
