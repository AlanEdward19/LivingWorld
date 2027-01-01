using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1367: a cidade não cuida igual de todos os bairros: a ronda passa menos num, a loja cobra mais noutro e a rua espera mais pelo conserto. Tudo do bloco <c>Neighborhoods</c> do cenário.</summary>
public class Neighborhoods1367Tests
{
    private const string Poor = "Vila do Mangue", Rich = "Alto do Mirante";

    private static JsonObject City(string id = "porto-aurora") => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", id + ".json")))!.AsObject();

    private static WorldState Open(JsonObject root)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static string? NameAt(WorldState world, CellCoord at) => world.Neighborhoods!.At(at)?.Name;

    [Theory]
    [InlineData("porto-aurora", "Vila do Mangue", "Alto do Mirante", "Jardim das Palmas")]
    [InlineData("serra-clara", "Baixada", "Colina do Sol", "Bairro das Flores")]
    public void Every_home_of_a_ready_city_is_in_the_district_its_name_says(string id, string poor, string rich, string middle)
    {
        var world = Open(City(id));
        var homes = world.Households.Where(h => world.Careers!.Tenancies!.All(t => t.Household != h.Id.Value)).GroupBy(h => NameAt(world, h.Location)!).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal((7, 7, 14), (homes[poor], homes[rich], homes[middle]));
        foreach (var rental in City(id)["Rentals"]!.AsArray().Where(r => new[] { poor, rich, middle }.Any(n => ((string)r!["Name"]!).Contains(n))))
            Assert.Contains(NameAt(world, new CellCoord((int)rental!["X"]!, (int)rental["Y"]!))!, (string)rental["Name"]!);
    }

    [Fact]
    public void The_round_stops_less_where_the_city_cares_less()
    {
        var world = Open(City());
        var city = world.ActiveCities().Single();
        var round = world.WatchRoundOf(city.Id, 12);
        var stops = new Dictionary<string, int>();
        for (int day = 0; day < 60; day++)
        {
            var at = city.Location;
            for (int i = 0; i < 40; i++)
            {
                at = round.Next(at, back: false, skip: day % 3, day)!.Value;
                stops[NameAt(world, at)!] = stops.GetValueOrDefault(NameAt(world, at)!) + 1;
            }
        }

        int Places(string name) => world.Households.Count(h => NameAt(world, h.Location) == name) + world.Workplaces.Count(w => NameAt(world, w.Location) == name);
        double poor = stops.GetValueOrDefault(Poor) / (double)Places(Poor), rich = stops[Rich] / (double)Places(Rich);
        Assert.True(poor > 0 && poor < rich * 0.7, $"paradas por lugar: pobre {poor:0.0}, rico {rich:0.0}");
    }

    [Fact]
    public void Who_lives_where_the_round_hardly_passes_fears_it_less_and_the_thief_picks_that_side()
    {
        var even = City();
        foreach (var area in even["Neighborhoods"]!["Areas"]!.AsArray()) area!["Patrol"] = 1.0;
        var (world, same) = (Open(City()), Open(even));
        Npc Resident(WorldState w, string name) => w.Households.Where(h => NameAt(w, h.Location) == name).Select(h => w.FindNpc(h.Head)!).First(n => n.AgeYears(w.CurrentDate) >= 18);
        foreach (var w in new[] { world, same }) CityWatch.Review(w, new TickContext(w, w.Rng, w.Scheduler));
        Assert.True(CityWatch.Density(world, world.ActiveCities().Single().Id) > 0);
        Assert.True(CrimeSystem.DeterrenceOf(world, Resident(world, Poor), 0) < CrimeSystem.DeterrenceOf(same, Resident(same, Poor), 0));
        Assert.Equal(CrimeSystem.DeterrenceOf(same, Resident(same, Rich), 0), CrimeSystem.DeterrenceOf(world, Resident(world, Rich), 0));

        // o mesmo sorteio nos dois mundos: com a ronda desigual, o que está no bairro esquecido tenta mais
        int Poorly(WorldState w)
        {
            var thief = Resident(w, "Jardim das Palmas");
            int hits = 0;
            for (int i = 0; i < 4000; i++)
                if (Theft.FindTarget(w, thief, TheftMotive.Opportunity, rng: w.Rng.OneShot($"t{i}")) is { } target && NameAt(w, target.Where) == Poor) hits++;
            return hits;
        }
        foreach (var w in new[] { world, same }) w.Workplaces.Single(s => s.LocationType.Id == 115).CreditTreasury(new Money(50_000_000)); // o caixa do bar, no bairro pobre, vale a pena
        var (more, less) = (Poorly(world), Poorly(same));
        Assert.True(more > less, $"com a ronda desigual {more}, com a igual {less}");
    }

    [Fact]
    public void The_same_thing_costs_more_in_the_rich_district_and_stays_so()
    {
        var root = City();
        root["Neighborhoods"]!["Areas"]!.AsArray().First(a => (string)a!["Name"]! == Poor)!["Prices"] = 1.5;
        foreach (var area in root["Neighborhoods"]!["Areas"]!.AsArray().Where(a => (string)a!["Name"]! == Poor)) area!["Prices"] = 1.5;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var (world, clock) = (loaded.World, loaded.Clock);
        var markets = world.Workplaces.Where(w => w.LocationType.Id == 5).ToList();
        var (center, poor) = (markets.Single(w => NameAt(world, w.Location) == "Centro"), markets.Single(w => NameAt(world, w.Location) == Poor));
        var food = new ResourceType(1);
        Assert.Equal((4L, 6L), (center.Prices[food], poor.Prices[food]));
        clock.Run(world, 24 * 10);
        Assert.InRange(poor.Prices[food], center.Prices[food] + 1, 100); // dez dias de mercado não apagam o bairro

        var bar = world.Workplaces.Single(w => w.LocationType.Id == 115);
        var beer = world.ObjectCatalog!.Find("bar-table")!.Uses!.First(u => u.Id == "bar-beer");
        Assert.Contains($"({Math.Round(beer.Place!.Price * 1.5)} moedas)", PlacePantry.Label(world, world.FindBuilding(bar.Building!.Value)!, beer));

        var fashion = Wardrobe.Rules(world)!.Fashion!;
        var boutique = world.Workplaces.Single(w => w.LocationType.Id == 111);
        Assert.Equal(fashion.StoreOf(111)!.PriceFactor * 1.3, Fashion.FactorAt(world, fashion.StoreOf(111), boutique), 6);
    }

    [Fact]
    public void The_worn_street_of_the_forgotten_district_waits_longer_for_the_repair()
    {
        static bool Repaired(double? upkeep)
        {
            var world = ScenarioRunner.Create(5).World;
            var city = world.ActiveCities().First();
            if (upkeep is { } care) world.UseNeighborhoods(new NeighborhoodRules { Areas = [new("Vila", 0, 0, world.Map.Width, world.Map.Height) { Upkeep = care }] });
            var culture = world.Npcs.First().Culture;
            world.AddTechnology(new Technology(culture, PavingTechnique.Category, new TechnologyVector([3, 0, 3]), 0, city.Id, null, [city.Id]));
            var ground = world.Ground!;
            int cell = ground.IndexOf(city.Location);
            ground.SetPaving(cell, GroundSurface.Gravel, world.StreetRules.RepairBelowPm * 3 / 4);
            city.CreditTreasury(new Money(1_000_000));
            PavingDecision.Monthly(world, new TickContext(world, world.Rng, world.Scheduler));
            return ground.Works.Any(w => w.Repair);
        }

        Assert.Equal((true, true, false), (Repaired(null), Repaired(1), Repaired(0.5)));
    }

    [Theory]
    [InlineData("Name", "\"\"", "Name")]
    [InlineData("Width", "0", "Width")]
    [InlineData("Patrol", "1.5", "Patrol")]
    [InlineData("Prices", "0", "Prices")]
    [InlineData("Upkeep", "-1", "Upkeep")]
    public void A_wrong_district_is_refused_by_name(string field, string value, string said)
    {
        var root = City();
        root["Neighborhoods"]!["Areas"]![2]![field] = JsonNode.Parse(value);
        Assert.Contains(said, ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void The_districts_are_saved_with_the_world_and_a_city_without_them_writes_nothing()
    {
        var world = Open(City());
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(Poor, NameAt(again, new CellCoord(9, 92)));

        var root = City();
        root.Remove("Neighborhoods");
        var plain = Open(root);
        Assert.DoesNotContain("\"Neighborhoods\"", WorldSnapshot.Serialize(plain));
        Assert.Equal(7, plain.LocalPrice(new CellCoord(9, 92), 7));
    }
}
