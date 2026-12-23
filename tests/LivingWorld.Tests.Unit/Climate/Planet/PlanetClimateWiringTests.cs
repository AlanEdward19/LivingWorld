using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Observation;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#311 e #312: o planeta chega à cidade. Com <c>Planet.Atmosphere</c> a climatologia dela é a do lugar no globo; sem o bloco,
/// regras, snapshot e hash são os de antes.</summary>
public sealed class PlanetClimateWiringTests
{
    private static string Scenario(string? weather, Action<JsonObject>? change = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        root["Climate"] = new JsonObject { ["Enabled"] = true };
        if (weather is not null) root["Climate"]!["Weather"] = JsonNode.Parse(weather);
        change?.Invoke(root);
        return root.ToJsonString();
    }

    private static WorldState World(string weather)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(weather));
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static string Air(double latitude, string extra = "") =>
        $$"""{ "LatitudeDeg": {{latitude}}, {{extra}} "Planet": { "Tectonics": {}, "Atmosphere": {}, "Ocean": {} } }""";

    [Fact]
    public void Without_the_blocks_nothing_new_is_written_and_the_rules_are_the_same_object()
    {
        string planet = JsonSerializer.Serialize(PlanetRules.Earth with { Tectonics = TectonicsRules.Earth });
        Assert.DoesNotContain("\"Atmosphere\"", planet);
        Assert.DoesNotContain("\"Ocean\"", planet);
        Assert.DoesNotContain("\"Site\"", JsonSerializer.Serialize(WeatherRules.Default));
        var climate = ClimateRules.Default with { Weather = WeatherRules.Default with { Planet = PlanetRules.Earth with { Tectonics = TectonicsRules.Earth } } };
        Assert.Same(climate, CityClimatology.Apply(climate, 42, ScenarioRunner.DefaultCalendar, null));
        Assert.Null(PlanetClimates.Of(climate.Weather!.Planet, 42));
    }

    [Fact]
    public void Worlds_taking_turns_do_not_generate_their_planet_again()
    {
        PlanetRules a = PlanetRules.Earth with { Tectonics = TectonicsRules.Earth, Atmosphere = new() }, b = a with { Ocean = new() };
        PlanetState? first = PlanetClimates.Of(a, 9), second = PlanetClimates.Of(b, 9);
        Assert.NotSame(first, second);
        Assert.Same(first, PlanetClimates.Of(a, 9));
        Assert.Same(second, PlanetClimates.Of(b with { }, 9)); // a mesma regra relida do snapshot
    }

    [Fact]
    public void City_gets_the_climate_of_its_latitude_and_the_planet_changes_with_it()
    {
        WeatherRules tropics = World(Air(4)).ClimateRules.Weather!, north = World(Air(58)).ClimateRules.Weather!;
        Assert.InRange(tropics.MeanTempC.Average(), 15, 32);
        Assert.InRange(north.MeanTempC.Average(), -15, 12);
        Assert.True(north.MeanTempC.Max() - north.MeanTempC.Min() > 2 * (tropics.MeanTempC.Max() - tropics.MeanTempC.Min()));
        Assert.All(new[] { tropics, north }, r =>
        {
            Assert.NotNull(r.Site);
            Assert.All(r.WetDaysPerMonth, d => Assert.InRange(d, 0, 30));
            Assert.All(r.DiurnalRangeC, d => Assert.InRange(d, 2, 25));
            Assert.InRange(r.WindRoseFrom.Sum(), 99, 101);
        });
    }

    [Fact]
    public void Southern_city_has_its_summer_in_january_through_the_calendar_shift()
    {
        var south = World(Air(-45)).ClimateRules.Weather!;
        Assert.True(south.MeanTempAt(15, 30, 12) > south.MeanTempAt(195, 30, 12) + 3);
    }

    [Fact]
    public void What_the_scenario_writes_by_hand_wins()
    {
        var rules = World(Air(40, """ "RainMmPerMonth": [1,2,3,4,5,6,7,8,9,10,11,12],""")).ClimateRules.Weather!;
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], rules.RainMmPerMonth);
        Assert.NotEqual(WeatherRules.Default.MeanTempC, rules.MeanTempC);
    }

    [Fact]
    public void World_on_a_planet_is_deterministic_and_survives_the_snapshot()
    {
        WorldState Run(string weather)
        {
            var (world, clock) = ScenarioLoaderV2.LoadWorld(Scenario(weather)).Value;
            clock.Run(world, 24 * 5);
            return world;
        }
        WorldState a = Run(Air(40)), b = Run(Air(40)), still = Run("""{ "LatitudeDeg": 40, "Planet": { "Tectonics": {} } }""");
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(still));
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(a.ClimateRules.Weather!.Site!.LongitudeDeg, restored.ClimateRules.Weather!.Site!.LongitudeDeg);
    }

    [Theory]
    [InlineData("""{ "Planet": { "Tectonics": {}, "Atmosphere": { "SurfacePressureHPa": 0 } } }""", "Climate.Weather.Planet.Atmosphere.SurfacePressureHPa")]
    [InlineData("""{ "Planet": { "Atmosphere": {} } }""", "Climate.Weather.Planet.Atmosphere: precisa de Tectonics")]
    [InlineData("""{ "Planet": { "Tectonics": {}, "Atmosphere": {}, "Ocean": { "SeaLevelM": 90000 } } }""", "Climate.Weather.Planet.Ocean.SeaLevelM")]
    public void Bad_block_fails_naming_the_field(string weather, string field)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(weather));
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void Higher_sea_drowns_the_coast_and_zero_leaves_the_map_alone()
    {
        var map = PlanetTectonics.Generate(TectonicsRules.Earth, 6371, 42);
        Assert.Same(map, map.WithSeaLevel(0));
        Assert.True(map.WithSeaLevel(150).LandFraction() < map.LandFraction() - 0.01);
        Assert.True(map.WithSeaLevel(-120).LandFraction() > map.LandFraction() + 0.01);
    }
}
