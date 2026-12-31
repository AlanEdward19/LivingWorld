using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#831: quem perde a casa, por qualquer causa, levanta um abrigo, volta a ele para dormir e beber, e a vila segue viva.</summary>
public sealed class Shelter831Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    /// <summary>Tira a casa das famílias como a queda de uma casa tira (a despensa se perde, quem estava dentro sai).</summary>
    private static void Raze(WorldState world, Func<Household, bool>? which = null)
    {
        var working = world.Workplaces.Where(w => w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        foreach (var home in world.Households.Where(h => h.Dwelling is not null && !working.Contains(h.Dwelling.Value) && (which?.Invoke(h) ?? true)).ToList())
        {
            if (home.Dwelling is not { } id) continue;
            foreach (var tenant in world.Households.Where(h => h.Dwelling == id))
            {
                foreach (var (resource, amount) in tenant.Stock.ToList()) tenant.Withdraw(resource, amount);
                tenant.Evict(world.CurrentDate.TotalHours);
            }
            foreach (var npc in world.AliveNpcIndex.Alive) if (npc.Interior?.Building == id) npc.ExitBuilding();
            world.RemoveBuilding(world.FindBuilding(id)!);
            world.TouchBuildings();
        }
    }

    private static (WorldState World, WorldClock Clock, Household Home) OneFamilyWithoutHome(ClimateRules? climate = null, ShelterRules? rules = null)
    {
        var (world, clock) = ScenarioRunner.Create(seed: 7, initialPopulation: 40, climateRules: climate,
            cityLayout: ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets with { Shelter = rules } });
        var home = world.Households.First(h => h.Members.Count >= 2 && h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) is >= 20 and < 50));
        Raze(world, h => h == home);
        return (world, clock, home);
    }

    private static void BuildShelter(WorldState world, Household home, bool onItsOwn = false)
    {
        home.Evict(world.CurrentDate.TotalHours - ShelterRules.Default.BuildHours, onItsOwn); // a casa caiu há mais tempo do que leva levantar o abrigo
        new ShelterSystem().Tick(world, Ctx(world));
    }

    [Fact]
    public void A_family_without_a_home_raises_a_shelter_on_its_own_lot_and_sleeps_there()
    {
        var (world, _, home) = OneFamilyWithoutHome();
        var lot = home.Location;
        new ShelterSystem().Tick(world, Ctx(world));
        Assert.True(home.IsHomeless); // acabou de perder a casa: ainda não deu tempo

        BuildShelter(world, home);

        Assert.False(home.IsHomeless);
        Assert.True(home.LostHome);
        Assert.Equal(lot, home.Location);
        var away = world.FindNpc(home.Head)!;
        away.MoveTo(new CellCoord(lot.X > 5 ? lot.X - 3 : lot.X + 3, lot.Y), world.CurrentDate.TotalHours);
        Assert.Equal((RestPlaceKind.Ground, lot), (RestPlaceResolver.Resolve(world, away).Kind, RestPlaceResolver.Resolve(world, away).Location));
    }

    [Fact]
    public void The_shelter_is_gone_when_the_family_has_a_home_again()
    {
        var (world, _, home) = OneFamilyWithoutHome();
        BuildShelter(world, home);

        home.MoveIn(world.Buildings[0].Id, world.Buildings[0].Position!.Value);

        Assert.Null(home.ShelterSinceTick);
        Assert.False(home.LostHome);
    }

    [Fact]
    public void A_family_put_out_of_a_house_that_still_stands_takes_shelter_in_a_work_building()
    {
        var (world, _) = ScenarioRunner.Create(seed: 7, initialPopulation: 40);
        var home = world.Households.First(h => h.Dwelling is not null && !h.IsEmpty);
        Assert.Contains(world.Workplaces, w => w.Building is not null);

        BuildShelter(world, home);

        Assert.False(home.IsHomeless);
        Assert.Contains(world.Workplaces, w => w.Building is not null && w.Location == home.Location);
    }

    [Fact]
    public void A_family_in_a_shelter_goes_for_water_like_any_other()
    {
        var (world, _, home) = OneFamilyWithoutHome();
        var adult = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) is >= 20 and < 50);
        adult.MoveTo(home.Location, world.CurrentDate.TotalHours);
        Assert.True(WaterFetch.On(world));
        Assert.False(WaterFetch.WantsToFetch(world, adult, world.CurrentDate.TotalHours));

        BuildShelter(world, home);

        Assert.True(WaterFetch.HomeNeedsWater(world, adult));
        Assert.True(WaterFetch.WantsToFetch(world, adult, world.CurrentDate.TotalHours));
    }

    [Fact]
    public void A_freezing_night_costs_less_in_a_shelter_than_in_the_open_and_nothing_at_home()
    {
        int Lost(bool homeless, bool shelter)
        {
            var (world, _, home) = OneFamilyWithoutHome(ClimateRules.Default with
            {
                Weather = WeatherRules.Default with { RoughSleepDeathPerDegNight = 0.000001, MeanTempC = Enumerable.Repeat(-8.0, 12).ToList() },
            });
            if (!homeless) home.MoveIn(world.Buildings[0].Id, home.Location);
            else if (shelter) BuildShelter(world, home);
            var npc = world.FindNpc(home.Head)!;
            npc.MoveTo(home.Location, world.CurrentDate.TotalHours);
            int before = npc.Health;
            new WeatherSystem().Tick(world, Ctx(world));
            return before - npc.Health;
        }

        int open = Lost(homeless: true, shelter: false), sheltered = Lost(homeless: true, shelter: true), housed = Lost(homeless: false, shelter: false);
        Assert.True(open > sheltered && sheltered > 0 && housed == 0, $"relento {open}, abrigo {sheltered}, casa {housed}");
    }

    [Fact]
    public void Whoever_has_nowhere_to_flee_keeps_doing_what_the_body_asks_next_to_a_dying_person()
    {
        // antes: a fuga sem destino, refeita a cada despertar, prendia a pessoa "em viagem" ao lado do doente até morrer de sede com água consigo
        var (world, made) = ScenarioRunner.Create(seed: 7, initialPopulation: 40);
        var clock = new WorldClock(made.Systems.Where(x => x is not ShelterSystem).ToList()); // sem abrigo: ninguém tem para onde fugir
        clock.Run(world, 24);
        Raze(world);
        var alive = world.AliveNpcIndex.Alive.ToList();
        var sick = alive[0];
        var work = world.Workplaces.First(w => w.Building is not null).Location;
        foreach (var npc in alive) npc.MoveTo(work, world.CurrentDate.TotalHours);
        var stuck = alive.ToDictionary(n => n.Id, _ => 0); // horas seguidas "em viagem" para lugar nenhum
        int longest = 0;
        for (int h = 0; h < 2 * 24; h++)
        {
            sick.SetHealth(1);
            clock.Run(world, 1);
            var market = MarketIndex.BuildForTick(world);
            foreach (var n in alive.Where(n => n.IsAlive))
            {
                bool nowhere = n.CurrentAction == ActionType.Travel
                    && (BehaviorDecisionSystem.TravelDestinationFor(world, n, market) ?? n.CurrentLocation) == n.CurrentLocation;
                longest = Math.Max(longest, stuck[n.Id] = nowhere ? stuck[n.Id] + 1 : 0);
            }
        }

        Assert.True(longest <= 6, $"{longest} horas seguidas em viagem para lugar nenhum"); // quem acabou de chegar decide no próximo despertar (medido: 4 h; antes do conserto, 17)
    }

    [Fact]
    public void A_hungry_family_in_a_shelter_buys_food_next_to_a_dying_person_instead_of_running_home()
    {
        // antes: chegava à venda, via alguém fraco, "fugia" para o abrigo sem comprar e voltava na hora seguinte, dia e noite
        var (world, clock) = ScenarioRunner.Create(seed: 7, initialPopulation: 40);
        clock.Run(world, 24 + 10);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var shop = world.Workplaces.First(w => w.Building is not null && w.Stock.GetValueOrDefault(food) > 50);
        var home = world.Households.First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) is >= 20 and < 50));
        Raze(world, h => h == home);
        BuildShelter(world, home);
        Assert.True(home.LostHome);
        long now = world.CurrentDate.TotalHours;
        var buyer = home.Members.Select(m => world.FindNpc(m)!).First(n => n.AgeYears(world.CurrentDate) is >= 20 and < 50);
        var sick = world.AliveNpcIndex.Alive.First(n => n.Household != home.Id);
        buyer.CreditWallet(new Money(1000));
        buyer.SetHunger(5, now);
        int bought = 0;
        for (int h = 0; h < 12; h++)
        {
            foreach (var n in new[] { buyer, sick }) n.MoveTo(shop.Location, world.CurrentDate.TotalHours);
            sick.SetHealth(1);
            clock.Run(world, 1);
            if (buyer.CurrentAction == ActionType.Buy || home.Stock.GetValueOrDefault(food) > 0) bought++;
        }

        Assert.True(bought > 0, "12 horas na venda, com dinheiro e comida à venda, e não comprou");
    }

    /// <summary>A família sem casa e outra casa com comida; ninguém tem laço com ela além do que o teste põe.</summary>
    private static (WorldState World, WorldClock Clock, Household Home, Household Other) GuestAndNeighbour(ShelterRules? rules = null)
    {
        var (world, clock, home) = OneFamilyWithoutHome(rules: rules);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var (from, to) in world.Relationships.Keys.Select(k => (k.From, k.To)).ToList())
            if (home.Members.Contains(from) || home.Members.Contains(to)) world.RemoveRelationship(new RelationshipKey(from, to));
        var kin = home.Members.SelectMany(m => LivingWorld.Simulation.Crime.Violence.KinOf(world, world.FindNpc(m)!)).Select(k => k.Household).ToHashSet();
        var other = world.Households.Last(h => h != home && !h.IsEmpty && h.Dwelling is not null && !kin.Contains(h.Id) && h.Stock.GetValueOrDefault(food) > 0
            && world.FindNpc(h.Head)!.AgeYears(world.CurrentDate) >= 20);
        return (world, clock, home, other);
    }

    private static void Befriend(WorldState world, Household from, Household to, double affection) =>
        world.GetOrCreateRelationship(new RelationshipKey(from.Head, to.Head), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, affection);

    [Fact]
    public void Whoever_likes_the_family_takes_it_in_and_shares_table_and_water_until_it_has_a_home()
    {
        var (world, _, home, friend) = GuestAndNeighbour();
        Befriend(world, friend, home, 90);

        new ShelterSystem().Tick(world, Ctx(world));

        Assert.Equal(friend.Dwelling, home.Dwelling);
        Assert.False(home.LostHome);
        Assert.Contains(home.Id.Value, world.Ground!.Lodgers);
        Assert.Equal(home.HostedSinceTick, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).FindHousehold(home.Id)!.HostedSinceTick);
        Assert.Equal(friend, WaterFetch.RoofPartner(world, home));
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long before = friend.Stock.GetValueOrDefault(food);
        Assert.NotNull(WaterFetch.DrawMealFromTable(world, home));
        Assert.Equal(before - 1, friend.Stock.GetValueOrDefault(food)); // acolher custa: o prato sai da despensa de quem acolheu
        Assert.True(world.Relationships[new RelationshipKey(home.Head, friend.Head)].Affection > 0); // gratidão
    }

    [Fact]
    public void The_family_taken_in_moves_out_when_its_own_house_is_ready()
    {
        var (world, clock, home, friend) = GuestAndNeighbour();
        Befriend(world, friend, home, 90);
        new ShelterSystem().Tick(world, Ctx(world));
        Assert.Contains(home.Id.Value, world.Ground!.Lodgers);

        for (int day = 0; day < 360 && world.Ground.Lodgers.Contains(home.Id.Value); day++) clock.Run(world, 24);

        Assert.DoesNotContain(home.Id.Value, world.Ground.Lodgers);
        Assert.True(home.IsEmpty || (home.Dwelling is not null && home.Dwelling != friend.Dwelling), "saiu do favor sem casa própria");
    }

    [Theory]
    [InlineData("sem afeto")]
    [InlineData("sem comida")]
    [InlineData("já acolhe outra")]
    [InlineData("por conta própria")]
    public void Nobody_is_forced_to_take_a_family_in(string why)
    {
        var (world, _, home, friend) = GuestAndNeighbour();
        if (why != "sem afeto") Befriend(world, friend, home, 90);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        if (why == "sem comida") friend.Withdraw(food, friend.Stock.GetValueOrDefault(food));
        if (why == "já acolhe outra")
        {
            var lodger = world.Households.First(h => h != home && h != friend && !h.IsEmpty && h.Dwelling is not null);
            lodger.MoveIn(friend.Dwelling!.Value, friend.Location);
            world.Ground!.Lodgers.Add(lodger.Id.Value);
        }

        BuildShelter(world, home, onItsOwn: why == "por conta própria"); // vendeu, abandonou a família, ou o cenário manda à rua

        Assert.True(home.LostHome); // ficou no abrigo
        Assert.NotNull(home.ShelterSinceTick);
        Assert.Equal(home.OnItsOwn, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).FindHousehold(home.Id)!.OnItsOwn);
    }

    [Fact]
    public void Whoever_owns_the_work_building_lets_the_family_in_only_if_they_want()
    {
        Household Out(bool liked)
        {
            var (world, _) = ScenarioRunner.Create(seed: 7, initialPopulation: 40);
            var home = world.Households.First(h => h.Dwelling is not null && !h.IsEmpty);
            var owner = world.AliveNpcIndex.Alive.First(n => n.Household != home.Id && n.AgeYears(world.CurrentDate) > 20
                && !LivingWorld.Simulation.Crime.Violence.KinOf(world, n).Any(k => k.Household == home.Id));
            foreach (var shop in world.Workplaces) shop.AssignOwner(owner.Id);
            foreach (var key in world.Relationships.Keys.Where(k => home.Members.Contains(k.To)).ToList()) world.RemoveRelationship(key);
            owner.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, liked ? 100 : 0, 50, 50).Value!);
            if (liked) world.GetOrCreateRelationship(new RelationshipKey(owner.Id, home.Head), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 30);
            foreach (var other in world.Households.Where(h => h != home)) other.Withdraw(new ResourceType(world.EconomyRules.FoodResourceId), other.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId))); // ninguém pode acolher em casa
            BuildShelter(world, home);
            return home;
        }

        Assert.True(Out(liked: false).IsHomeless); // a casa segue de pé, o lote não é dela e ninguém abre a porta: rua
        Assert.False(Out(liked: true).IsHomeless);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Children_alone_have_a_shelter_only_if_an_adult_of_the_town_cares(bool cares)
    {
        var (world, _, home, friend) = GuestAndNeighbour();
        foreach (var id in home.Members) world.FindNpc(id)!.SetHealth(1); // ninguém da família de pé
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Household != home.Id)) npc.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, 0, 50, 50).Value!);
        foreach (var other in world.Households.Where(h => h != home)) other.Withdraw(new ResourceType(world.EconomyRules.FoodResourceId), other.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)));
        if (cares) Befriend(world, friend, home, 90);

        BuildShelter(world, home);

        Assert.Equal(!cares, home.IsHomeless);
    }

    [Fact]
    public void With_the_rule_off_whoever_loses_the_house_stays_in_the_street_as_before()
    {
        var (world, _, home, friend) = GuestAndNeighbour(new ShelterRules { Enabled = false });
        Befriend(world, friend, home, 90);

        BuildShelter(world, home);

        Assert.True(home.IsHomeless);
        Assert.False(CityLayoutRanges.Read(System.Text.Json.Nodes.JsonNode.Parse("""{ "Streets": { "Shelter": { "WarmthC": -1 } } }""")!.AsObject()).IsSuccess);
        Assert.Equal(9, CityLayoutRanges.Read(System.Text.Json.Nodes.JsonNode.Parse("""{ "Streets": { "Shelter": { "BuildHours": 9 } } }""")!.AsObject()).Value!.Streets.ShelterOf.BuildHours);
    }

    [Fact]
    public void The_shelter_goes_up_before_the_night_frost_is_charged()
    {
        var order = ScenarioRunner.DefaultSystems().Select(x => x.GetType()).ToList();

        Assert.InRange(order.IndexOf(typeof(ShelterSystem)), 0, order.IndexOf(typeof(LivingWorld.Simulation.Climate.WeatherSystem)) - 1);
    }

    [Fact]
    public void The_shelter_survives_saving_and_a_world_without_one_does_not_write_it()
    {
        var (world, _, home) = OneFamilyWithoutHome();
        Assert.DoesNotContain("ShelterSinceTick", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        Assert.DoesNotContain("HostedSinceTick", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        Assert.DoesNotContain("OnItsOwn", WorldSnapshot.Serialize(world), StringComparison.Ordinal);

        BuildShelter(world, home);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(home.ShelterSinceTick, reopened.FindHousehold(home.Id)!.ShelterSinceTick);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }

    [Theory]
    [Trait("Category", "Scenario")]
    [InlineData(2)]
    [InlineData(9)]
    [InlineData(13)]
    public void A_village_that_loses_every_home_before_winter_keeps_most_of_its_people_and_rebuilds(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed: seed, initialPopulation: 100);
        clock.Run(world, 300 * 24);
        int before = world.AliveNpcIndex.Alive.Count;
        Raze(world);
        clock.Run(world, 360 * 24);

        int after = world.AliveNpcIndex.Alive.Count, families = world.Households.Count(h => !h.IsEmpty), housed = world.Households.Count(h => h is { IsEmpty: false, Dwelling: not null });
        Assert.True(after >= before * 0.75, $"semente {seed}: {before} → {after}");
        Assert.True(housed >= families * 0.75, $"semente {seed}: {housed} de {families} famílias com casa");
    }
}
