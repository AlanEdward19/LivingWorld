using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>#189: a casa aquecida — a lenha que o frio pede, comprar ou catar, o frio que sobra no corpo, a roupa de inverno e a candeia.
/// O mundo de criação começa em janeiro; os testes de um mecanismo rodam só o tempo e a casa (o resto da vila parado).</summary>
public sealed class HearthTests
{
    private const int DayHours = 24;
    private static readonly HearthRules Rules = HearthRules.Default;
    private static readonly ResourceType Fuel = new(Rules.FuelResourceId), Fibre = new(Rules.FibreResourceId), Lamp = new(Rules.LampResourceId), Food = new(1);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState NewWorld(ulong seed = 1, HearthRules? rules = null, int population = 20) =>
        ScenarioRunner.Create(seed, initialPopulation: population, hearthRules: rules).World;

    private static void RunHome(WorldState world, int days, IWorldEventSink? sink = null) =>
        new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s.Name is "climate-year" or "weather" or HearthSystem.SystemName).ToList(), sink: sink)
            .Run(world, days * DayHours);

    private static void Empty(WorldState world, params ResourceType[] resources)
    {
        foreach (var household in world.Households)
            foreach (var resource in resources)
                if (household.Stock.GetValueOrDefault(resource) is > 0 and var units) household.Withdraw(resource, units);
        if (!resources.Contains(Fuel)) return;
        foreach (var house in world.Hearth!.Houses) house.EmberMilli = 0;
    }

    private static void Broke(WorldState world)
    {
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
    }

    private static long Money(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    // ---------- opcional por mundo, determinismo e snapshot

    [Fact]
    public void Turned_off_leaves_no_trace_in_the_snapshot_the_catalogs_or_the_town()
    {
        var world = NewWorld(rules: HearthRules.Disabled);
        RunHome(world, 3);
        string json = WorldSnapshot.Serialize(world);

        Assert.DoesNotContain("Hearth", json);
        Assert.DoesNotContain(world.Workplaces, w => w.LocationType.Id == Rules.Yard.LocationTypeId);
        Assert.Equal([1, 2], world.PopulationCatalog.ProfessionIds);
        Assert.All(world.Households, h => Assert.Equal(0, h.Stock.GetValueOrDefault(Fuel)));
    }

    [Fact]
    public void Turning_it_on_changes_the_world_hash_and_the_same_seed_repeats_it()
    {
        static string Hash(HearthRules rules)
        {
            var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 12, hearthRules: rules);
            clock.Run(world, 5 * DayHours);
            return WorldSnapshot.CanonicalHash(world);
        }

        Assert.Equal(Hash(Rules), Hash(Rules));
        Assert.NotEqual(Hash(Rules), Hash(HearthRules.Disabled));
    }

    [Fact]
    public void The_reopened_world_continues_identically()
    {
        var (world, clock) = ScenarioRunner.Create(3, initialPopulation: 12);
        clock.Run(world, 20 * DayHours);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        clock.Run(world, 15 * DayHours);
        ScenarioRunner.Create(3, initialPopulation: 12).Clock.Run(reopened, 15 * DayHours);

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }

    // ---------- a lenha que o frio pede

    [Fact]
    public void The_fire_asks_for_more_wood_the_colder_the_day_and_none_on_a_mild_one()
    {
        var world = NewWorld();
        var home = world.Households.First(h => !h.IsHomeless);

        int freezing = HearthSystem.NeedMilli(world, Rules, home, -5), cool = HearthSystem.NeedMilli(world, Rules, home, 5);
        Assert.True(freezing > cool && cool > 0, $"{freezing} a −5 °C, {cool} a 5 °C");
        Assert.Equal(0, HearthSystem.NeedMilli(world, Rules, home, Rules.ComfortC - Rules.PassiveC));
    }

    [Fact]
    public void A_fuller_house_asks_for_more_wood()
    {
        var world = NewWorld(population: 60);
        var bySize = world.Households.Where(h => !h.IsHomeless).OrderBy(h => h.Members.Count).ToList();
        Household few = bySize[0], many = bySize[^1];
        Assert.True(many.Members.Count > few.Members.Count);
        few.LiveIn(many.Dwelling!.Value); // a mesma casa: só a gente muda

        Assert.True(HearthSystem.NeedMilli(world, Rules, many, 0) > HearthSystem.NeedMilli(world, Rules, few, 0));
    }

    [Fact]
    public void Wood_is_conserved_what_was_cut_is_in_stock_or_burnt()
    {
        var (world, clock) = ScenarioRunner.Create(4, initialPopulation: 30);
        long Stock(ResourceType resource) =>
            world.Households.Sum(h => h.Stock.GetValueOrDefault(resource)) + world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(resource));
        ResourceType[] all = [Fuel, Fibre, Lamp];
        var start = all.Select(Stock).ToList();
        clock.Run(world, 40 * DayHours);

        for (int i = 0; i < all.Length; i++)
            Assert.Equal(start[i] + world.ResourceProduced.GetValueOrDefault(all[i]), Stock(all[i]) + world.ResourceConsumed.GetValueOrDefault(all[i]));
        Assert.True(world.ResourceConsumed.GetValueOrDefault(Fuel) > 0, "queimou lenha em janeiro");
    }

    // ---------- comprar: comida ou lenha

    /// <summary>Uma vila sem lenha em casa, com lenha à venda; devolve quanto comprou no primeiro dia a casa em que mora um
    /// bebê ou um velho. <paramref name="frail"/> falso = a mesma casa como se ele sentisse o frio igual a um adulto.</summary>
    private static long FirstDayPurchase(long cash, long pantry, bool frail)
    {
        var world = NewWorld(rules: Rules with { GatherUnitsPerDay = 0, FrailWeight = frail ? Rules.FrailWeight : 1 }, population: 80);
        Empty(world, Fuel);
        Broke(world);
        var yard = world.Workplaces.First(w => w.LocationType.Id == Rules.Yard.LocationTypeId);
        yard.Deposit(Fuel, 5_000, world.EconomyRules);
        bool Frail(NpcId id) => world.FindNpc(id)!.AgeYears(world.CurrentDate) is < 1 or >= 60;
        var home = world.Households.Where(h => !h.IsHomeless && h.Members.Any(Frail) && !h.Members.All(Frail)).OrderByDescending(h => h.Members.Count).First();
        if (home.Stock.GetValueOrDefault(Food) is > 0 and var food) home.Withdraw(Food, food);
        if (pantry > 0) home.Deposit(Food, pantry);
        var adult = home.Members.Select(id => world.FindNpc(id)!).First(n => n.AgeYears(world.CurrentDate) is >= 18 and < 60);
        adult.CreditWallet(new Money(cash));
        RunHome(world, 1);
        return home.Stock.GetValueOrDefault(Fuel) + world.ResourceConsumed.GetValueOrDefault(Fuel);
    }

    [Fact]
    public void A_house_with_bread_and_coin_buys_its_wood_and_the_coin_only_changes_hands()
    {
        Assert.True(FirstDayPurchase(cash: 400, pantry: 200, frail: false) >= 5);

        var world = NewWorld(population: 30);
        Empty(world, Fuel);
        world.Workplaces.First(w => w.LocationType.Id == Rules.Yard.LocationTypeId).Deposit(Fuel, 5_000, world.EconomyRules);
        long before = Money(world);
        RunHome(world, 2);
        Assert.True(world.Households.Any(h => h.Stock.GetValueOrDefault(Fuel) > 0), "alguém comprou");
        Assert.Equal(before, Money(world));
    }

    [Fact]
    public void A_poor_house_with_an_empty_larder_keeps_its_coins_for_bread()
    {
        long fed = FirstDayPurchase(cash: 60, pantry: 200, frail: false), hungry = FirstDayPurchase(cash: 60, pantry: 0, frail: false);

        Assert.True(hungry < fed, $"despensa vazia comprou {hungry}, cheia {fed}");
    }

    [Fact]
    public void The_same_poor_house_spends_more_on_wood_because_a_baby_or_an_old_person_lives_there()
    {
        long asAdults = FirstDayPurchase(cash: 60, pantry: 0, frail: false), frail = FirstDayPurchase(cash: 60, pantry: 0, frail: true);

        Assert.True(frail > asAdults, $"com o frágil comprou {frail}, sem {asAdults}: a escolha é da casa, não uma regra fixa");
    }

    // ---------- catar

    [Fact]
    public void A_house_with_no_wood_and_no_coin_sends_someone_to_the_woods_at_the_cost_of_the_day_and_of_hunger()
    {
        var world = NewWorld();
        Empty(world, Fuel);
        Broke(world);
        long standing = world.Hearth!.Cities[0].StandingMilli;
        var hungerBefore = world.Npcs.ToDictionary(n => n.Id, n => n.HungerAt(DayHours));
        RunHome(world, 1);

        var house = world.Hearth!.Houses.First(h => h.GatherDay >= 0);
        var gatherer = world.FindNpc(new NpcId(house.Gatherer))!;
        Assert.True(HearthNow.GathersToday(world, gatherer, house.GatherDay), "o dia dele é da lenha");
        Assert.True(gatherer.HungerAt(DayHours) < hungerBefore[gatherer.Id], "catar lenha dá fome");
        Assert.True(world.Hearth!.Cities[0].StandingMilli < standing, "a lenha saiu da mata");
    }

    [Fact]
    public void With_the_woods_gone_nobody_gathers_and_the_house_goes_cold_once()
    {
        var world = NewWorld(rules: Rules with { WoodlandHaPerFounder = 0 });
        Empty(world, Fuel);
        var sink = new Sink();
        RunHome(world, 5, sink);

        Assert.All(world.Hearth!.Houses, h => Assert.True(h.ChillCenti > 0 && h.GatherDay == -1));
        Assert.Equal(world.Hearth.Houses.Count, sink.Events.Count(e => e.Kind == WorldEventKind.HouseWentCold));
    }

    // ---------- o corpo no frio

    /// <summary>A mesma vila com lenha farta e sem nenhuma, um mês fechado de inverno.</summary>
    private static (WorldState Warm, WorldState Cold) WarmAndCold(ulong seed = 1, HearthRules? rules = null)
    {
        var off = (rules ?? Rules) with { WoodlandHaPerFounder = 0 };
        var warm = NewWorld(seed, off, 40);
        var cold = NewWorld(seed, off, 40);
        foreach (var household in warm.Households) household.Deposit(Fuel, 500);
        RunHome(warm, 32);
        RunHome(cold, 32);
        return (warm, cold);
    }

    [Fact]
    public void A_house_without_wood_carries_more_risk_of_death_and_most_for_the_baby_and_the_old()
    {
        var (warm, cold) = WarmAndCold();
        var id = cold.Npcs.First(n => n.Household is { } h && !cold.FindHousehold(h)!.IsHomeless).Id;
        Npc shivering = cold.FindNpc(id)!;

        Assert.Equal(1, HearthNow.ColdHazard(warm, warm.FindNpc(id)!, 70));
        double old = HearthNow.ColdHazard(cold, shivering, 70), baby = HearthNow.ColdHazard(cold, shivering, 0.5), adult = HearthNow.ColdHazard(cold, shivering, 30);
        Assert.True(old > adult && baby > adult && adult > 1, $"velho {old:F3}, bebê {baby:F3}, adulto {adult:F3}");
    }

    [Fact]
    public void The_cold_house_spreads_a_winter_disease_more()
    {
        var (warm, cold) = WarmAndCold();
        var id = cold.Hearth!.Houses[0].Household;

        Assert.Equal(1, HearthNow.ContagionFactor(warm, warm.FindHousehold(new HouseholdId(id))!));
        Assert.True(HearthNow.ContagionFactor(cold, cold.FindHousehold(new HouseholdId(id))!) > 1);
    }

    [Fact]
    public void People_in_cold_houses_get_hungrier()
    {
        var rules = Rules with { WoodlandHaPerFounder = 0, HungerPerC = 0.1 };
        var warm = NewWorld(1, rules, 40);
        var cold = NewWorld(1, rules, 40);
        foreach (var household in warm.Households) household.Deposit(Fuel, 500);
        RunHome(warm, 1);
        RunHome(cold, 1);

        Assert.True(cold.Npcs.Sum(n => n.HungerAt(DayHours)) < warm.Npcs.Sum(n => n.HungerAt(DayHours)));
    }

    // ---------- roupa de inverno

    [Fact]
    public void Without_a_winter_garment_a_field_hand_is_likelier_to_miss_a_freezing_day()
    {
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 30);
        clock.Run(world, 3 * DayHours);
        var hand = world.Npcs.First(n => n.IsAlive && n.Employer is { } e && world.FindWorkplace(e)!.LocationType.Id == 1 && world.Hearth!.GarmentOf(n.Id.Value) is not null);
        foreach (var region in world.Weather!.Regions) region.MeanCenti = -600;

        double dressed = HearthNow.OutdoorLoss(world, hand);
        world.Hearth!.GarmentOf(hand.Id.Value)!.Condition = 0;
        double bare = HearthNow.OutdoorLoss(world, hand);
        foreach (var region in world.Weather!.Regions) region.MeanCenti = 1500;

        Assert.True(bare > dressed, $"sem roupa {bare:F2}, com {dressed:F2}");
        Assert.Equal(0, HearthNow.OutdoorLoss(world, hand));
    }

    [Fact]
    public void The_household_spins_and_sews_a_garment_out_of_fibre_by_lamplight_and_records_who_made_it()
    {
        var world = NewWorld(rules: Rules with { GarmentWorkHours = 6, SewHoursPerEvening = 3 });
        var home = world.Households.First(h => !h.IsHomeless && h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 18));
        var needy = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) >= 1);
        world.Hearth!.GarmentOf(needy.Id.Value)!.Condition = 100; // puída
        home.Deposit(Fibre, Rules.FibrePerGarment);
        home.Deposit(Lamp, 5);
        var sink = new Sink();
        RunHome(world, 3, sink);

        var made = world.Hearth.GarmentOf(needy.Id.Value)!;
        Assert.True(made.Condition > 9_000, $"peça nova: {made.Condition}");
        var sewn = sink.Events.First(e => e.Kind == WorldEventKind.WinterGarmentMade).Payload.Split('|');
        Assert.Contains(home.Members, m => m.Value.ToString() == sewn[0]);
    }

    [Fact]
    public void A_garment_wears_on_cold_days_and_goes_to_a_housemate_when_its_owner_dies()
    {
        var world = NewWorld(population: 40);
        var home = world.Households.First(h => h.Members.Count(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 1) >= 2);
        var pair = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.AgeYears(world.CurrentDate) >= 1).Take(2).ToList();
        foreach (var id in home.Members) if (world.Hearth!.GarmentOf(id.Value) is { } g) g.Condition = 9_000;
        world.Hearth!.GarmentOf(pair[0].Id.Value)!.Condition = 10_000;
        world.Hearth!.GarmentOf(pair[1].Id.Value)!.Condition = 3_000;
        pair[0].Die(world.CurrentDate);
        RunHome(world, 2);

        int inherited = world.Hearth!.GarmentOf(pair[1].Id.Value)!.Condition;
        Assert.Null(world.Hearth.GarmentOf(pair[0].Id.Value));
        Assert.InRange(inherited, 9_800, 9_999); // a do morto, já com dois dias de uso no frio
    }

    // ---------- luz

    [Fact]
    public void Without_a_lamp_the_house_goes_to_bed_earlier_and_without_a_fire_earlier_still()
    {
        var world = NewWorld(population: 40);
        RunHome(world, 1);
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 25 and < 50 && n.Household is { } h && world.Hearth!.House(h.Value) is not null);
        var house = world.Hearth!.House(npc.Household!.Value.Value)!;
        long noon = DayHours * 1 + 12;
        double Bed(bool lamp, int burned)
        {
            (house.LampOn, house.BurnedMilli) = (lamp, burned);
            return PersonalRhythm.HoursToBed(world, npc, world.ActionCatalog.Rhythm!, LifeStage.Adult, noon);
        }

        double lit = Bed(true, 400), firelight = Bed(false, 400), dark = Bed(false, 0);
        Assert.True(dark < firelight && firelight < lit, $"escuro {dark:F1}, fogo {firelight:F1}, candeia {lit:F1}");
    }

    [Fact]
    public void The_lamp_burns_tallow_every_dark_evening_and_goes_out_when_there_is_none()
    {
        var world = NewWorld(rules: Rules with { Lamp = Rules.Lamp with { UnitsPerWorkerDay = 0 } });
        Empty(world, Lamp);
        world.Households.First(h => !h.IsHomeless).Deposit(Lamp, 1);
        RunHome(world, 1);

        var lit = world.Hearth!.Houses.Where(h => h.LampOn).ToList();
        Assert.Equal(world.Households.First(h => !h.IsHomeless).Id.Value, Assert.Single(lit).Household);
        Assert.Equal(1, world.ResourceConsumed.GetValueOrDefault(Lamp));
    }
}
