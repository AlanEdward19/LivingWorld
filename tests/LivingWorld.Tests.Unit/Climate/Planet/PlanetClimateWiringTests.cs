using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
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

    /// <summary>Cada planeta ocupa megabytes: trocado o mundo, a memória volta.</summary>
    [Fact]
    public void Planet_is_forgotten_with_the_world_that_used_it()
    {
        var gone = Used();
        for (int i = 0; i < 10 && gone.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.False(gone.IsAlive);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference Used() => new(PlanetClimates.Of(PlanetRules.Earth with { Tectonics = TectonicsRules.Earth, Atmosphere = new() }, 77));
    }

    /// <summary>O gerador lê a chuva do mês como 365 dias ÷ meses do ano: o planeta de ano curto (3 lunações) chove o mesmo por dia que o de
    /// 12, e o de dia de 12 horas, metade por dia do mundo.</summary>
    [Theory]
    [InlineData(100, 24, 1.0)]
    [InlineData(365.25, 12, 0.5)]
    public void Rain_per_day_does_not_depend_on_how_many_months_the_year_has(double yearDays, double dayHours, double expected)
    {
        var state = PlanetClimates.Of(PlanetRules.Earth with { Tectonics = TectonicsRules.Earth, Atmosphere = new() }, 9)!;
        double PerDay(WorldCalendar calendar)
        {
            var c = SiteClimatology.Of(state.Climate, 45, 0, 0, calendar);
            var rules = WeatherRules.Default with { RainMmPerMonth = c.RainMmPerMonth, WetDaysPerMonth = c.WetDaysPerMonth };
            int year = calendar.DaysPerMonth * calendar.MonthsPerYear, days = 40_000 / year * year;
            var row = new WeatherRegionRow();
            var rng = new WorldRng(3);
            double rain = 0;
            for (int d = 0; d < days; d++)
            {
                ulong shared = rng.DeriveState(d), local = rng.DeriveState(1_000_000 + d);
                WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), d % year + 0.5,
                    calendar.DaysPerMonth, calendar.MonthsPerYear, d == 0);
                rain += row.PrecipTenths / 10.0;
            }
            return rain / days;
        }
        var other = PlanetAstronomy.Calendar(PlanetRules.Earth with { YearDays = yearDays, DayHours = dayHours });
        Assert.InRange(PerDay(other) / PerDay(ScenarioRunner.DefaultCalendar), expected * 0.93, expected * 1.07);
    }

    /// <summary>A planta do Novo mundo não roda o tempo: não paga o clima do planeta, e os locais saem onde a criação os põe.</summary>
    [Fact]
    public void Plan_of_the_new_world_skips_the_climate_and_places_the_same_buildings()
    {
        string json = Scenario(Air(45));
        var plan = ScenarioLoaderV2.LoadPlan(json);
        Assert.True(plan.IsSuccess, plan.Error);
        Assert.Null(plan.Value!.ClimateRules.Weather!.Site);
        var made = World(Air(45));
        Assert.NotNull(made.ClimateRules.Weather!.Site);
        Assert.Equal(made.Workplaces.Select(w => (w.Id, w.Location)), plan.Value.Workplaces.Select(w => (w.Id, w.Location)));
    }

    /// <summary>Com <c>Cosmos</c>, a luz, a gravidade e o ar do clima são os da estrela e do planeta dele: outra estrela, outro clima.</summary>
    [Fact]
    public void Star_and_planet_of_the_universe_drive_the_climate()
    {
        AtmosphereRules Lit(string cosmos, out WeatherRules weather)
        {
            var loaded = ScenarioLoaderV2.LoadWorld(Scenario(Air(45), root => root["Cosmos"] = JsonNode.Parse(cosmos)));
            Assert.True(loaded.IsSuccess, loaded.Error);
            weather = loaded.Value.World.ClimateRules.Weather!;
            return weather.Planet!.Atmosphere!;
        }
        var sun = Lit("{}", out var temperate);
        Assert.InRange(sun.SolarConstantWm2, 1330, 1390);
        Assert.InRange(sun.GravityMs2, 9.6, 10.0);
        Assert.Equal(1013.25, sun.SurfacePressureHPa, 6);
        // estrela 8% menos luminosa: 2% mais fria no mesmo raio
        var dim = Lit("""{ "Home": { "Star": { "TempK": 5650, "RadiusSolar": 1 }, "World": { "PressureKPa": 80 } } }""", out var cold);
        Assert.InRange(dim.SolarConstantWm2 / sun.SolarConstantWm2, 0.85, 0.96);
        Assert.Equal(800, dim.SurfacePressureHPa, 6);
        Assert.True(cold.MeanTempC.Average() < temperate.MeanTempC.Average() - 3, $"{cold.MeanTempC.Average():F1} × {temperate.MeanTempC.Average():F1}");
    }

    [Theory]
    [InlineData(""" "SolarConstantWm2": 1200 """, "{}", "Climate.Weather.Planet.Atmosphere.SolarConstantWm2")]
    [InlineData(""" "Settlement": { "MinMeanC": 20, "MaxMeanC": 10 } """, "{}", "Settlement.MinMeanC/MaxMeanC")]
    [InlineData(""" "Settlement": { "StepC": 0 } """, "{}", "Settlement.StepC")]
    [InlineData(""" "Settlement": { "StepRainMm": -1 } """, "{}", "Settlement.StepRainMm")]
    [InlineData(""" "Settlement": { "StepElevationM": 99999 } """, "{}", "Settlement.StepElevationM")]
    [InlineData(""" "Storms": { "TropicalEyeRingKm": 1 } """, "{}", "Storms.TropicalEyeRingKm")]
    [InlineData(""" "Storms": { "TropicalWindFalloff": 9 } """, "{}", "Storms.TropicalWindFalloff")]
    [InlineData(""" "Storms": { "TropicalRainFalloffKm": 0 } """, "{}", "Storms.TropicalRainFalloffKm")]
    [InlineData("", """{ "Home": { "World": { "PressureKPa": 0 } } }""", "Cosmos.Home")]
    public void Climate_that_disagrees_with_the_universe_fails_naming_the_field(string air, string cosmos, string field)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario($$"""{ "LatitudeDeg": 45, "Planet": { "Tectonics": {}, "Atmosphere": { {{air}} } } }""",
            root => root["Cosmos"] = JsonNode.Parse(cosmos)));
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    /// <summary>A longitude pedida que cai no mar vira a da terra escolhida, e o clima, o sol e os eventos do céu usam o mesmo lugar.</summary>
    [Theory]
    [InlineData("\"Atmosphere\": {}, \"Ocean\": {}")]
    [InlineData("\"Ocean\": null")]
    public void World_has_one_place_on_the_planet_and_it_is_land(string rest)
    {
        WorldState At(double lon)
        {
            var loaded = ScenarioLoaderV2.LoadWorld(Scenario(
                $$"""{ "LatitudeDeg": 45, "Planet": { "Tectonics": { "SiteLongitudeDeg": {{lon}} }, {{rest}} } }""", root => root["Cosmos"] = new JsonObject()));
            Assert.True(loaded.IsSuccess, loaded.Error);
            return loaded.Value.World;
        }
        var first = At(0);
        var map = PlanetTectonics.Generate(TectonicsRules.Earth, 6371, first.Map.Seed);
        double Column(bool land) => Enumerable.Range(-90, 180).Select(i => i * 2.0 + 0.5).First(lon => map.IsLand(map.RowOf(45) * map.Width + map.ColumnOf(lon)) == land);
        double dry = Column(true), wet = Column(false);
        Assert.Equal((45, dry), (At(dry).Place.LatitudeDeg, At(dry).Place.LongitudeDeg));
        var moved = At(wet);
        Assert.NotEqual(wet, moved.Place.LongitudeDeg);
        Assert.True(map.IsLand(map.RowOf(45) * map.Width + map.ColumnOf(moved.Place.LongitudeDeg)));
        Assert.Equal((moved.Place.LatitudeDeg, moved.Place.LongitudeDeg), LivingWorld.Simulation.Cosmos.SkyDamage.Site(moved));
        if (moved.ClimateRules.Weather!.Site is { } site) Assert.Equal((site.LatitudeDeg, site.LongitudeDeg), (moved.Place.LatitudeDeg, moved.Place.LongitudeDeg));
        // #876: o lugar fica gravado, não é refeito ao abrir
        Assert.Equal(moved.Place, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(moved)).Place);
        Assert.Equal(moved.Place, PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(moved, out _)).Place);
        // meia-noite do lugar no instante 0: o sol está do outro lado do planeta
        var sky = moved.Cosmos!;
        var (_, noon) = LivingWorld.Domain.Cosmos.HomePlanet.SurfacePoint(sky.World.Spin, sky.Home.PositionKm(sky.World, 0) * -1, 0);
        Assert.InRange(Math.Abs((noon - moved.Place.LongitudeDeg + 720) % 360 - 180), 0, 5); // a equação do tempo
    }

    /// <summary>Com <c>Settlement</c> a vila fica onde gente viveria, em qualquer semente (sem ele, a célula pedida na semente 2 é um pico a
    /// 3.700 m e −15 °C, e em 71 de 2.000 sementes a latitude inteira é mar), e o relevo do mapa, o sol e o clima são os de lá.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    [InlineData(57)]
    public void People_settle_the_nearest_temperate_land(ulong seed)
    {
        WeatherRules Settled(string atmosphere, out WorldState world)
        {
            var loaded = ScenarioLoaderV2.LoadWorld(Scenario($$"""{ "Planet": { "Tectonics": {}, "Atmosphere": {{atmosphere}}, "Ocean": {} } }""", root => root["Seed"] = seed));
            Assert.True(loaded.IsSuccess, loaded.Error);
            world = loaded.Value.World;
            return world.ClimateRules.Weather!;
        }
        var asked = Settled("{}", out _);
        Assert.False(asked.MeanTempC.Average() is > 5 and < 19 && asked.RainMmPerMonth.Sum() is > 400 and < 1700);
        var home = Settled("""{ "Settlement": {} }""", out var world);
        Assert.InRange(home.MeanTempC.Average(), 5, 19);
        Assert.InRange(home.RainMmPerMonth.Sum(), 400, 1700);
        Assert.InRange(home.Site!.ElevationM, 0, 500);
        Assert.Equal(home.LatitudeDeg, home.Site.LatitudeDeg);
        var land = PlanetTectonics.Site(PlanetClimates.Of(world)!.Map, TectonicsRules.Earth, home.LatitudeDeg, home.Site.LongitudeDeg).Value!;
        Assert.InRange(world.Map.Cells.Min(c => c.Altitude), land.Relief.BaseAltitude, land.Relief.BaseAltitude + 9);
    }

    /// <summary>#875: o peso de cada falta ao escolher o lugar. Num planeta em que nada serve, quem perdoa a altura e quem perdoa o frio ficam em lugares diferentes.</summary>
    [Fact]
    public void Weight_of_each_lack_is_data_and_decides_where_the_village_goes()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario("""{ "Planet": { "Tectonics": {}, "Atmosphere": {}, "Ocean": {} } }"""));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var planet = PlanetClimates.Of(loaded.Value.World)!;
        var picky = new SettlementRules { MinMeanC = 40, MaxMeanC = 41, MinRainMm = 9000, MaxRainMm = 9001, MaxElevationM = 0 };
        int plain = picky.Choose(planet.Map, planet.Climate, 45, 0);
        Assert.Equal(plain, (picky with { StepC = 5, StepRainMm = 200, StepElevationM = 500 }).Choose(planet.Map, planet.Climate, 45, 0));
        int hot = (picky with { StepC = 0.01, StepRainMm = 20_000 }).Choose(planet.Map, planet.Climate, 45, 0), wet = (picky with { StepC = 100, StepRainMm = 1 }).Choose(planet.Map, planet.Climate, 45, 0);
        Assert.NotEqual(hot, wet);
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

        // a forma posicional, a dos saves: lugar, atmosfera e mar voltam iguais, e o planeta é o mesmo
        var saved = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(a, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(saved));
        var (before, after) = (a.ClimateRules.Weather, saved.ClimateRules.Weather!);
        Assert.True(before.Site.CycloneShare.Count == 12 && before.Planet is { Atmosphere.Storms: not null, Ocean: not null });
        foreach (var (was, now) in new (object?, object?)[] { (before.Site, after.Site), (before.Planet!.Atmosphere, after.Planet!.Atmosphere), (before.Planet.Ocean, after.Planet.Ocean) })
            Assert.Equal(JsonSerializer.Serialize(was), JsonSerializer.Serialize(now));
        Assert.Same(PlanetClimates.Of(a), PlanetClimates.Of(saved));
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
