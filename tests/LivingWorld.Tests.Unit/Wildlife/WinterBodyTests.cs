using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Climate;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Wildlife;

/// <summary>#167: o inverno no corpo — a estação na morte e a noite de geada sem teto no contágio.</summary>
public sealed class WinterBodyTests
{
    private sealed class Nobody : IWorldEventSink
    {
        public void Record(WorldEvent evt) { }
    }

    private static ClimateRules Climate(double? season, double? rough) =>
        ClimateRules.Default with { Weather = ClimateRules.Default.Weather! with { SeasonDeathPerC = season, RoughSleepContagion = rough } };

    private static WorldState World(double? season, double? rough) =>
        ScenarioRunner.Create(3, initialPopulation: 100, climateRules: Climate(season, rough)).World;

    [Fact]
    public void Cold_months_weigh_more_warm_months_less_and_the_year_stays_the_same()
    {
        var world = World(0.0215, null);
        double[] months = Enumerable.Range(0, 12).Select(m => WeatherNow.SeasonHazard(world, m * world.Calendar.HoursPerMonth)).ToArray();

        Assert.Equal(1, months.Average(), 9);
        Assert.True(months[0] > 1.1 && months[6] < 0.9, string.Join(" ", months));
        Assert.Equal(months[1], WeatherNow.SeasonHazard(world, 13 * world.Calendar.HoursPerMonth)); // o ano seguinte repete
        Assert.Equal(1, WeatherNow.SeasonHazard(World(null, null), 0));
    }

    [Fact]
    public void People_crowd_indoors_only_in_the_cold_months()
    {
        var world = ScenarioRunner.Create(3, initialPopulation: 40,
            climateRules: ClimateRules.Default with { Weather = ClimateRules.Default.Weather! with { IndoorContagionPerC = 0.043 } }).World;
        long month = world.Calendar.HoursPerMonth;
        Assert.InRange(WeatherNow.IndoorContagion(world, 0), 1.1, 1.5);
        Assert.Equal(1, WeatherNow.IndoorContagion(world, 6 * month));
        Assert.Equal(1, WeatherNow.IndoorContagion(World(null, null), 0));
    }

    private static int Caught(double? rough, bool roof)
    {
        var world = World(null, rough);
        var clock = new WorldClock([new WeatherSystem(), new OutbreakSystem()]);
        clock.Run(world, 24);
        int caught = 0;
        for (int day = 0; day < 150; day++)
        {
            foreach (var row in world.Weather!.Regions) row.Frost = true; // geada em todo lugar, em todo braço
            foreach (var npc in world.Npcs) npc.SetHealth(100);
            if (!roof) foreach (var home in world.Households) if (!home.IsHomeless) home.Evict(world.CurrentDate.TotalHours);
            new OutbreakSystem().Tick(world, new Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new Nobody()));
            caught += world.Infections.Count(i => i.Disease == 2 && i.InfectedTick == world.CurrentDate.TotalHours);
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }
        return caught;
    }

    [Fact]
    public void Sleeping_rough_in_the_frost_catches_more_of_what_the_cold_favours()
    {
        int roof = Caught(3, roof: true), rough = Caught(3, roof: false), off = Caught(null, roof: false);
        Assert.True(rough > roof, $"relento {rough}, teto {roof}");
        Assert.True(rough > off, $"com a regra {rough}, sem {off}");
    }

    [Theory]
    [InlineData("RoughSleepContagion", 0.5)]
    [InlineData("RoughSleepContagion", 21)]
    [InlineData("SeasonDeathPerC", -0.1)]
    [InlineData("SeasonDeathPerC", 0.5)]
    [InlineData("IndoorContagionPerC", -0.1)]
    [InlineData("IndoorContagionPerC", 0.6)]
    public void A_value_out_of_range_is_refused_with_the_name_of_the_field(string field, double value)
    {
        var payload = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]))!.AsObject();
        payload["Climate"]!["Weather"]![field] = value;
        var loaded = ScenarioLoaderV2.LoadWorld(payload.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"Climate.Weather.{field}", loaded.Error);
    }

    [Fact]
    public void Off_leaves_no_trace_in_the_snapshot()
    {
        string json = WorldSnapshot.Serialize(World(null, null));
        Assert.DoesNotContain("SeasonDeathPerC", json);
        Assert.DoesNotContain("IndoorContagionPerC", json);
        Assert.DoesNotContain("RoughSleepContagion", json);
    }
}
