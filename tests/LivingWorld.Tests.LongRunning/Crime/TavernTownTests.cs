using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Crime;

/// <summary>#164: a bebida no motor inteiro. A vila do menu ganha, só por dado, uma cervejaria que serve: gente contratada, grão comprado da
/// lavoura, bebida produzida, vendida e bebida. O par troca só o bloco <c>Crime.Drink</c>: a mesma vila, a mesma semente.</summary>
public class TavernTownTests
{
    private const int Tavern = 30, Brewer = 30, Drink = 50; // longe dos ids da vila, que já ganhou lenheiro e curandeiro

    private sealed class Log(CrimeTally tally) : IWorldEventSink
    {
        public void Record(WorldEvent evt) => tally.Record(evt);
    }

    internal static (WorldState World, WorldClock Clock) Town(ulong seed, bool drink)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = seed;
        root["ProfessionIds"]!.AsArray().Add(Brewer);
        root["Dynamics"]!["ProfessionBiases"]!.AsArray().Add(new JsonObject { ["ProfessionId"] = Brewer, ["Weight"] = 0.4, ["Name"] = "Cervejeiro", ["NameFemale"] = "Cervejeira" });
        root["WageByProfession"]![Brewer.ToString(CultureInfo.InvariantCulture)] = 90;
        root["LocationTypeByProfession"]![Brewer.ToString(CultureInfo.InvariantCulture)] = Tavern;
        root["MarketLocationTypeIds"]!.AsArray().Add(Tavern);
        root["PriceFloor"]![$"{Drink}"] = 1;
        root["PriceCeiling"]![$"{Drink}"] = 10;
        root["CapacityByResourceLocation"]![$"{Drink},{Tavern}"] = 4000;
        root["CapacityByResourceLocation"]![$"1,{Tavern}"] = 200;
        root["Recipes"]![$"{Tavern}"] = new JsonObject
        {
            ["Inputs"] = new JsonObject { ["1"] = 1 },
            ["Outputs"] = new JsonObject { [$"{Drink}"] = 40 },
            ["RequiresCellResource"] = null,
            ["MaxWorkersPerCycle"] = 6,
        };
        var forge = root["Workplaces"]!.AsArray().First(w => (int)w!["LocationTypeId"]! == 2)!;
        root["Workplaces"]!.AsArray().Add(new JsonObject
        {
            ["LocationTypeId"] = Tavern,
            ["X"] = (int)forge["X"]!,
            ["Y"] = (int)forge["Y"]!,
            ["MaxVacancies"] = 6,
            ["Treasury"] = 500_000,
            ["Stock"] = new JsonObject(),
            ["Prices"] = new JsonObject { [$"{Drink}"] = 2 },
        });
        root["Crime"] = new JsonObject
        {
            ["Drink"] = new JsonObject { ["Enabled"] = drink, ["ResourceId"] = Drink, ["VenueLocationTypeIds"] = new JsonArray(Tavern) },
        };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        return loaded.IsSuccess ? loaded.Value : throw new InvalidOperationException(loaded.Error);
    }

    private static (double PerPersonYear, long Drunk, int Alive, string Text) Years(ulong seed, bool drink, int years)
    {
        var (world, plain) = Town(seed, drink);
        var tally = new CrimeTally();
        var clock = new WorldClock(plain.Systems, plain.MaxIterationsPerTick, new Log(tally));
        double personYears = 0;
        for (int month = 0; month < 12 * years; month++)
        {
            clock.Run(world, 30L * world.Calendar.HoursPerDay);
            personYears += world.AliveNpcIndex.Alive.Count / 12.0;
        }
        var bar = world.Workplaces.Where(w => w.LocationType.Id == Tavern).ToList();
        long shelf = bar.Sum(w => w.Stock.GetValueOrDefault(new ResourceType(Drink))), brewers = bar.Sum(w => w.Employees.Count);
        int free = world.AliveNpcIndex.Alive.Count(n => n.Wallet.Amount >= 32);
        long drunk = world.ResourceConsumed.GetValueOrDefault(new ResourceType(Drink));
        return (tally.Assaults / personYears, drunk, world.AliveNpcIndex.Alive.Count,
            string.Create(CultureInfo.InvariantCulture, $"semente={seed} bebida={drink} agressoes={tally.Assaults} por_mil_pa={1000 * tally.Assaults / personYears:F2} homicidios={tally.Homicides} bebidas={drunk} vivos={world.AliveNpcIndex.Alive.Count} estoque={shelf} grao={bar.Sum(w => w.Stock.GetValueOrDefault(new ResourceType(1)))} feitas={world.ResourceProduced.GetValueOrDefault(new ResourceType(Drink))} cervejeiros={brewers} caixa={bar.Sum(w => w.Treasury.Amount)} com_folga={free}"));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void A_town_with_a_tavern_drinks_what_it_brews_and_has_more_fights_per_person_year()
    {
        int years = int.Parse(Environment.GetEnvironmentVariable("LW_TAVERN_YEARS") ?? "10", CultureInfo.InvariantCulture);
        int seeds = int.Parse(Environment.GetEnvironmentVariable("LW_TAVERN_SEEDS") ?? "6", CultureInfo.InvariantCulture);
        var runs = Enumerable.Range(1, seeds).SelectMany(s => new[] { (Seed: (ulong)s, Drink: true), (Seed: (ulong)s, Drink: false) })
            .AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount)).Select(r => (r.Seed, r.Drink, Result: Years(r.Seed, r.Drink, years))).ToList();
        string text = string.Join("\n", runs.Select(r => r.Result.Text));
        if (Environment.GetEnvironmentVariable("LW_TAVERN_OUT") is { Length: > 0 } path) File.WriteAllText(path, text + "\n");
        var with = runs.Where(r => r.Drink).ToList();
        var without = runs.Where(r => !r.Drink).ToList();
        Assert.All(with, r => Assert.True(r.Result.Drunk > 0, "ninguém bebeu\n" + text));
        Assert.All(without, r => Assert.Equal(0, r.Result.Drunk));
        Assert.All(runs, r => Assert.True(r.Result.Alive > 0, "vila extinta\n" + text));
        Assert.True(with.Average(r => r.Result.PerPersonYear) > without.Average(r => r.Result.PerPersonYear), text);
    }
}
