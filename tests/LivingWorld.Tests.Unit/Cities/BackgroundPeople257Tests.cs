using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Background;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using City = LivingWorld.Domain.Cities.City;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#257 (ADR-0095): os moradores de fundo enchem a rua por conta fechada, sem estado por pessoa; quem é encontrado vira pessoa inteira e não volta; a moeda e a gente se conservam.</summary>
public class BackgroundPeople257Tests(BackgroundPeople257Tests.Seen seen, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<BackgroundPeople257Tests.Seen>
{
    private const long Minute = 60_000, Hour = 60 * Minute, Day = 24 * Hour;
    private const int People = 2400;

    /// <summary>Um mundo só para os testes que apenas perguntam onde a gente está.</summary>
    public sealed class Seen
    {
        internal WorldState World { get; } = With();
    }

    private static WorldState With(int people = People) => CarBays1418Tests.World("campina-do-poente", edit: root =>
    {
        foreach (var city in root["Cities"]!.AsArray())
            if ((string)city!["Name"]! == "Goteira City")
                city["Background"] = new JsonObject { ["Population"] = people, ["CoinsEach"] = 400, ["CarsPerHour"] = 800, ["Homes"] = new JsonArray(230, 231, 234, 237, 240, 243, 244) };
    });

    private static City Goteira(WorldState world) => world.ActiveCities().Single(c => c.Name == "Goteira City");

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount + (c.Background?.Purse ?? 0));

    [Fact]
    public void The_centre_is_full_by_day_and_almost_empty_before_dawn()
    {
        var world = seen.World;
        var city = Goteira(world);
        var text = new StringBuilder();
        (double People, double Cars) Around(int hour)
        {
            int cells = (int)(120 / world.Players.CellM), people = 0, cars = 0;
            bool Close(CellCoord c) => (long)(c.X - city.Location.X) * (c.X - city.Location.X) + (long)(c.Y - city.Location.Y) * (c.Y - city.Location.Y) <= (long)cells * cells;
            for (int k = 0; k < 12; k++)
            {
                long now = Day + hour * Hour + k * 5 * Minute;
                people += BackgroundCrowd.Walking(world, city, now).Count(w => Close(w.At(now)));
                cars += BackgroundTraffic.Between(world, city, now, now).Count(c => Close(c.Route[(int)((now - c.OutMs) / c.CellMs)]));
            }
            text.AppendLine($"{hour}h: {people / 12.0:F1} andando e {cars / 12.0:F1} carros a até 120 m; na cidade {BackgroundCrowd.Walking(world, city, Day + hour * Hour).Count} a pé");
            return (people / 12.0, cars / 12.0);
        }

        var first = Stopwatch.StartNew();
        BackgroundCrowd.Walking(world, city, Day + 10 * Hour);
        text.AppendLine($"primeira pergunta: gente {first.ElapsedMilliseconds} ms");
        first.Restart();
        CarBays.Of(world);
        text.AppendLine($"vagas (já existiam): {first.ElapsedMilliseconds} ms");
        first.Restart();
        BackgroundTraffic.Between(world, city, Day + 10 * Hour, Day + 10 * Hour);
        text.AppendLine($"primeira pergunta: carros {first.ElapsedMilliseconds} ms");
        var (ten, six, three) = (Around(10), Around(18), Around(3));
        output.WriteLine(text.ToString());
        Assert.True(ten.People >= 20 && six.People >= 20, text.ToString());
        Assert.True(ten.Cars >= 5 && six.Cars >= 5, text.ToString());
        Assert.True(three.People < ten.People / 4 && three.Cars < ten.Cars / 4, text.ToString());
    }

    [Fact]
    public void No_passing_car_drives_through_another()
    {
        var world = seen.World;
        var city = Goteira(world);
        long from = Day + 8 * Hour;
        int pairs = 0;
        for (long now = from; now < from + 10 * Minute; now += 200)
        {
            var at = BackgroundTraffic.Between(world, city, now, now)
                .Select(c => (Car: c, Body: CarGround.Body.Of(world, c.Model)!.Value))
                .Select(c => (c.Body, Pose: CarGround.PoseOn([.. c.Car.Line.Select(p => (p.X / 2.0, p.Y / 2.0))], (now - c.Car.OutMs) / (double)c.Car.CellMs, c.Body.Axle * 2))).ToList();
            for (int i = 0; i < at.Count; i++)
                for (int j = i + 1; j < at.Count; j++, pairs++)
                    Assert.False(CarGround.Touch(at[i].Pose, at[i].Body, at[j].Pose, at[j].Body), $"dois carros no mesmo lugar às {now}: {at[i].Pose} e {at[j].Pose}");
        }
        Assert.True(pairs > 1000);
    }

    [Fact]
    public void The_same_seed_gives_the_same_street_and_asking_changes_nothing()
    {
        var (one, two) = (seen.World, With());
        long now = Day + 9 * Hour;
        string Street(WorldState w) => string.Join(";", BackgroundCrowd.Walking(w, Goteira(w), now).Select(p => $"{p.Id.Value}@{p.At(now)}")) + string.Join(";", BackgroundTraffic.Between(w, Goteira(w), now, now).Select(c => $"{c.Id}:{c.OutMs}:{c.Model.Id}"));
        string saved = JsonSerializer.Serialize(Goteira(two), WorldSnapshot.PersistedJson);
        BackgroundCrowd.Walking(two, Goteira(two), now + 5 * Day); // a ordem das perguntas não importa
        string street = Street(two);
        Assert.Equal(Street(one), street);
        Assert.Equal(saved, JsonSerializer.Serialize(Goteira(two), WorldSnapshot.PersistedJson));
        var opened = JsonSerializer.Deserialize<City>(saved, WorldSnapshot.PersistedJson)!; // o save guarda só a contagem, e a rua volta igual
        Assert.Equal((People, People * 400L), (opened.Background!.Alive, opened.Background.Purse));
        Goteira(two).Settle(opened.Background);
        Assert.Equal(street, Street(two));
    }

    [Fact]
    public void Whoever_is_met_becomes_a_full_person_on_the_spot_and_never_goes_back()
    {
        var world = With();
        var clock = CarBays1418Tests._clock!;
        clock.Run(world, 10);
        var city = Goteira(world);
        long now = world.CurrentDate.TotalMilliseconds, people = CityPopulationQuery.Residents(world, city.Id), coins = Coins(world);
        var walk = BackgroundCrowd.Walking(world, city, now)[0];
        var shown = BackgroundPromotion.Person(world, city, walk.Id, walk.At(now), 0);

        Assert.True(MaterializationSystem.EnsureMaterialized(world, walk.Id).IsSuccess);
        var met = world.FindNpc(walk.Id)!;
        Assert.Equal((shown.Name, shown.Sex, shown.BirthDate, shown.Personality), (met.Name, met.Sex, met.BirthDate, met.Personality));
        Assert.Equal(walk.At(now), met.CurrentLocation);
        Assert.NotNull(world.FindHousehold(met.Household!.Value)!.Dwelling);
        Assert.DoesNotContain(BackgroundCrowd.Walking(world, city, now), w => w.Id == walk.Id);
        Assert.Equal((people, coins), (CityPopulationQuery.Residents(world, city.Id), Coins(world)));

        clock.Run(world, 72);
        Assert.True(world.FindNpc(walk.Id) is not null || world.ColdArchive.Lookup(walk.Id.Value) is not null);
        Assert.False(city.Background!.Has(walk.Id));
        Assert.Empty(city.PoolNpcIds);
        Assert.Equal(People - 1, city.Background.Alive); // ninguém emigra da conta
    }

    [Fact]
    public void Only_adults_live_in_the_count()
    {
        var world = seen.World;
        var city = Goteira(world);
        for (int i = 0; i < 300; i++)
            Assert.InRange(BackgroundPromotion.Person(world, city, new NpcId(city.Background!.FirstId + i), city.Location, 0).AgeYears(world.CurrentDate), 18, 72);
    }

    [Fact]
    public void A_pickpocket_takes_from_the_shared_purse_and_the_passers_by_see()
    {
        var world = With();
        CarBays1418Tests._clock!.Run(world, 10);
        var city = Goteira(world);
        long now = world.CurrentDate.TotalMilliseconds;
        var thief = world.Npcs.First(n => n.IsAlive && n.City == city.Id && n.AgeYears(world.CurrentDate) >= 20);
        var spot = BackgroundCrowd.Walking(world, city, now).Select(w => w.At(now)).First(c => BuildingGroundIndex.Covering(world, c) is null && BackgroundCrowd.Passing(world, city, c, 8).Count >= 2);
        thief.ExitBuilding();
        thief.MoveTo(spot, world.CurrentDate.TotalHours);
        var pocket = Theft.CrowdPocket(world, thief);
        Assert.NotNull(pocket);
        long coins = Coins(world), purse = city.Background!.Purse;
        int seen = 0;
        for (int i = 0; i < 30; i++)
        {
            int cases = world.Crime!.Cases.Count;
            Theft.Commit(world, new TickContext(world, world.Rng, world.Scheduler), thief, TheftMotive.Opportunity, pocket.Value, world.Rng.OneShot($"test-{i}"));
            seen += world.Crime.Cases.Count - cases;
        }
        Assert.True(city.Background.Purse < purse);
        Assert.Equal(coins, Coins(world));
        Assert.True(seen > 0);
    }

    [Fact]
    public void Their_spending_reaches_the_shops_and_no_coin_is_lost()
    {
        var world = With();
        var city = Goteira(world);
        long coins = Coins(world), purse = city.Background!.Purse;
        var system = new BackgroundEconomySystem();
        string before = JsonSerializer.Serialize(city, WorldSnapshot.PersistedJson);
        system.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        Assert.NotEqual(before, JsonSerializer.Serialize(city, WorldSnapshot.PersistedJson)); // sem o sistema, o mundo guardado é outro
        for (int day = 0; day < 400; day++) system.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        Assert.True(city.Background.Lent > 0 && city.Background.Purse > purse / 2); // o capital de giro tem teto: a bolsa não seca
        Assert.Equal(coins, Coins(world));
    }

    [Fact]
    public void Full_people_live_the_same_day_with_and_without_the_crowd_nobody_meets()
    {
        // o agregado antigo mudava o tamanho da cidade e, com ele, o dia das pessoas inteiras
        var world = seen.World;
        var city = Goteira(world);
        var bare = CarBays1418Tests.World("campina-do-poente");
        Assert.Equal(CityPopulationQuery.Population(bare, Goteira(bare).Id), CityPopulationQuery.Population(world, city.Id));
        Assert.Equal(bare.Npcs.Select(n => (n.Id, n.Name, n.Wallet)), world.Npcs.Select(n => (n.Id, n.Name, n.Wallet))); // os mesmos ids, logo os mesmos sorteios
        var (without, with) = (CityOccupancy.ResolveGrownBounds(bare, Goteira(bare), CityPopulationQuery.Population(bare, Goteira(bare).Id)).Bounds, CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds);
        Assert.Equal((without.Origin, without.Width, without.Height), (with.Origin, with.Width, with.Height));
        Assert.DoesNotContain("Background", JsonSerializer.Serialize(Goteira(bare), WorldSnapshot.PersistedJson)); // sem o bloco, o save e o hash são os de antes
    }

    [Fact]
    public void The_city_scope_sends_each_walk_and_each_passing_car_once()
    {
        var world = With();
        var city = Goteira(world);
        world.CurrentDate = WorldDate.FromMilliseconds(world.CurrentDate.Calendar, Day + 10 * Hour);
        var scope = new VisualScope(VisualScopeKind.City, city.Id.Value.ToString());
        var first = LivingScopeProjector.Build(world, scope);
        var walkers = first.Npcs.Where(n => n.Background).ToList();
        Assert.True(walkers.Count >= 20, $"{walkers.Count} a pé");
        Assert.All(walkers, w => Assert.True(w.Route is { Count: > 1 } && w.RouteArrivalAtMs > w.RouteDepartedAtMs && world.FindNpc(w.Id) is null));
        Assert.Equal(first.Npcs.Select(n => n.Id.Value).Order(), first.Npcs.Select(n => n.Id.Value));
        Assert.Equal(first.Npcs.Count, first.Npcs.Select(n => n.Id).Distinct().Count());
        Assert.Contains(first.Cars, c => c.Passing);
        var again = LivingScopeProjector.Build(world, scope);
        foreach (var walker in walkers) Assert.Same(walker, again.Npcs.Single(n => n.Id == walker.Id)); // a mesma ida, o mesmo registro: o delta não a repete
        Assert.DoesNotContain(LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.World, "world")).Npcs, n => n.Background); // no mapa do mundo, só quem é pessoa inteira
    }
}
