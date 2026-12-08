using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Climate;

/// <summary>#309 (ADR-0062): o planeta e a lua como dado; dia, ano, estação, luar e maré derivados; a luz do dia e a estação da
/// climatologia lidas pelo tempo do motor (e daí pelo acordar, pela lavoura e pela folhagem).</summary>
public sealed class PlanetAstronomyTests
{
    private const int CalendarDays = 360;

    private static double Daylight(PlanetRules planet, double lat, double doy, int daysInYear = CalendarDays) =>
        PlanetAstronomy.DaylightHours(planet, lat, doy, daysInYear);

    /// <summary>A fórmula que o motor usava antes da #309 (constantes no código), copiada como referência.</summary>
    private static double LegacyDaylight(double lat, double dayOfYear, int daysInYear)
    {
        double realDay = dayOfYear * 365.0 / daysInYear;
        double declTurns = -23.44 / 360.0 * DeterministicMath.CosTurns((realDay + 10) / 365.0);
        double latTurns = Math.Clamp(lat, -89.0, 89.0) / 360.0;
        double tanLat = DeterministicMath.SinTurns(latTurns) / DeterministicMath.CosTurns(latTurns);
        double tanDecl = DeterministicMath.SinTurns(declTurns) / DeterministicMath.CosTurns(declTurns);
        double c = Math.Clamp(-tanLat * tanDecl, -1.0, 1.0);
        double lo = 0, hi = 0.5;
        for (int i = 0; i < 40; i++)
        {
            double mid = (lo + hi) / 2;
            if (DeterministicMath.CosTurns(mid) > c) lo = mid; else hi = mid;
        }
        return 48.0 * (lo + hi) / 2;
    }

    [Fact]
    public void Default_planet_gives_the_pre_309_daylight_bit_for_bit()
    {
        foreach (double lat in new[] { 51.8, -33.9, 0, 70 })
            for (int d = 0; d < CalendarDays; d++)
                Assert.Equal(LegacyDaylight(lat, d + 0.5, CalendarDays), Daylight(PlanetRules.Default, lat, d + 0.5));
    }

    [Fact]
    public void Earth_reproduces_the_known_longest_and_shortest_day_and_their_months()
    {
        var days = Enumerable.Range(0, CalendarDays).Select(d => (Day: d, Hours: Daylight(PlanetRules.Earth, 51.5, d + 0.5))).ToList();
        var longest = days.MaxBy(x => x.Hours);
        var shortest = days.MinBy(x => x.Hours);
        // Londres: 16 h 38 min em 21/6 e 7 h 50 min em 21/12 com a refração (o modelo é geométrico: até ~20 min a menos)
        Assert.InRange(longest.Hours, 16.63 - 0.4, 16.63);
        Assert.InRange(shortest.Hours, 7.83 - 0.4, 7.83);
        Assert.Equal(5, longest.Day / 30); // junho
        Assert.Contains(shortest.Day / 30, new[] { 11, 0 }); // dezembro (o solstício cai no fim do ano do calendário)
        Assert.All(days, x => Assert.InRange(Daylight(PlanetRules.Earth, 0, x.Day + 0.5), 11.9, 12.1)); // equador
    }

    [Fact]
    public void Daylight_at_60N_in_june_is_much_longer_than_at_the_equator_and_inverts_in_the_south()
    {
        double june = 5 * 30 + 21;
        Assert.InRange(Daylight(PlanetRules.Earth, 60, june) - Daylight(PlanetRules.Earth, 0, june), 6, 7.5);
        Assert.True(Daylight(PlanetRules.Earth, -60, june) < 6.5);
    }

    [Fact]
    public void Zero_axial_tilt_gives_no_seasons_twelve_hours_and_a_flat_temperature_year()
    {
        var flat = PlanetRules.Earth with { AxialTiltDeg = 0 };
        for (int d = 0; d < CalendarDays; d++)
            foreach (double lat in new[] { 0, 51.8, 80 })
                Assert.InRange(Daylight(flat, lat, d + 0.5), 11.999, 12.001);

        var rules = WeatherRules.Default with { Planet = flat };
        double annual = WeatherRules.Default.MeanTempC.Average();
        Assert.InRange(rules.MeanTempAt(15, 30, 12), annual - 1e-9, annual + 1e-9);
        Assert.InRange(rules.MeanTempAt(195, 30, 12), annual - 1e-9, annual + 1e-9);
        // controle: com o eixo da Terra janeiro e julho diferem ~12 °C
        Assert.True(WeatherRules.Default.MeanTempAt(195, 30, 12) - WeatherRules.Default.MeanTempAt(15, 30, 12) > 10);
    }

    [Fact]
    public void A_steeper_axis_widens_the_seasonal_temperature_swing()
    {
        var steep = WeatherRules.Default with { Planet = PlanetRules.Earth with { AxialTiltDeg = 46.88 } };
        double earthSwing = WeatherRules.Default.MeanTempAt(195, 30, 12) - WeatherRules.Default.MeanTempAt(15, 30, 12);
        double steepSwing = steep.MeanTempAt(195, 30, 12) - steep.MeanTempAt(15, 30, 12);
        Assert.InRange(steepSwing / earthSwing, 1.999, 2.001);
    }

    [Fact]
    public void Eccentric_orbit_makes_the_northern_spring_and_summer_longer_than_autumn_and_winter()
    {
        static int LongDays(PlanetRules p) => Enumerable.Range(0, 3650).Count(i => Daylight(p, 45, i / 10.0 + 0.05, 365) > 12) / 10;
        int earth = LongDays(PlanetRules.Earth), circular = LongDays(PlanetRules.Earth with { Eccentricity = 0 });
        Assert.InRange(circular, 181, 184); // metade do ano
        Assert.InRange(earth - circular, 3, 6); // Terra: 186,4 d de equinócio a equinócio no norte contra 178,8 d
    }

    [Fact]
    public void Tides_follow_the_moon_period_spring_at_new_and_full_moon_neap_at_the_quarters()
    {
        var earth = PlanetRules.Earth;
        double month = earth.Moon!.SynodicPeriodDays;
        Assert.InRange(PlanetAstronomy.TideRange(earth, 0), 0.999, 1.0);
        Assert.InRange(PlanetAstronomy.TideRange(earth, month / 2), 0.999, 1.0);
        Assert.InRange(PlanetAstronomy.TideRange(earth, month / 4), 0.36, 0.38); // (2,17 − 1) / (2,17 + 1)
        Assert.True(DailySwing(earth, 0) > 2 * DailySwing(earth, month / 4)); // o nível segue: águas vivas × mortas

        var fastMoon = earth with { Moon = earth.Moon with { SynodicPeriodDays = 20 } };
        Assert.InRange(PlanetAstronomy.TideRange(fastMoon, 10), 0.999, 1.0);
        Assert.True(PlanetAstronomy.TideRange(earth, 10) < 0.8); // controle: com a lua da Terra o dia 10 não é sizígia

        var moonless = earth with { Moon = null };
        Assert.Equal(PlanetAstronomy.TideRange(moonless, 0), PlanetAstronomy.TideRange(moonless, month / 4));
    }

    private static double DailySwing(PlanetRules p, double day)
    {
        var levels = Enumerable.Range(0, 96).Select(i => PlanetAstronomy.TideLevel(p, day + i / 96.0)).ToList();
        return levels.Max() - levels.Min();
    }

    [Fact]
    public void Moon_light_is_dark_at_new_moon_and_full_at_half_the_synodic_month()
    {
        var earth = PlanetRules.Earth;
        Assert.InRange(PlanetAstronomy.MoonLight(earth, 0), 0, 1e-9);
        Assert.InRange(PlanetAstronomy.MoonLight(earth, earth.Moon!.SynodicPeriodDays / 2), 1 - 1e-9, 1);
        Assert.Equal(0, PlanetAstronomy.MoonLight(earth with { Moon = null }, 15));
    }

    [Fact]
    public void Calendar_comes_from_the_planet_and_the_default_planet_imposes_the_engine_calendar()
    {
        Assert.Equal(ScenarioRunner.DefaultCalendar, PlanetAstronomy.Calendar(PlanetRules.Default));
        Assert.Equal(ScenarioRunner.DefaultCalendar, PlanetAstronomy.Calendar(PlanetRules.Earth));
        var other = PlanetRules.Earth with { DayHours = 30, YearDays = 500, Moon = new MoonRules { SynodicPeriodDays = 40 } };
        Assert.Equal(new WorldCalendar(30, 38, 13), PlanetAstronomy.Calendar(other));
        Assert.Equal(12, PlanetAstronomy.Calendar(other with { Moon = null }).MonthsPerYear);
    }

    [Fact]
    public void Invalid_planet_values_are_rejected_with_the_field()
    {
        Assert.Null(PlanetAstronomy.Validate(PlanetRules.Earth));
        Assert.Contains("AxialTiltDeg", PlanetAstronomy.Validate(PlanetRules.Earth with { AxialTiltDeg = 120 }));
        Assert.Contains("Eccentricity", PlanetAstronomy.Validate(PlanetRules.Earth with { Eccentricity = 0.9 }));
        Assert.Contains("DayHours", PlanetAstronomy.Validate(PlanetRules.Earth with { DayHours = 0 }));
        Assert.Contains("Moon.SynodicPeriodDays", PlanetAstronomy.Validate(PlanetRules.Earth with { Moon = new MoonRules { SynodicPeriodDays = 0 } }));
    }

    private static (WorldState World, WorldClock Clock) World(PlanetRules? planet, ulong seed = 3) =>
        ScenarioRunner.Create(seed, initialPopulation: 5,
            climateRules: ClimateRules.Default with { Weather = WeatherRules.Default with { Planet = planet } });

    [Fact]
    public void The_world_daylight_and_the_sunrise_npcs_wake_to_read_the_planet()
    {
        var (earth, ce) = World(null);
        var (flat, cf) = World(PlanetRules.Earth with { AxialTiltDeg = 0 });
        ce.Run(earth, 3 * 24);
        cf.Run(flat, 3 * 24);

        Assert.Equal(720, flat.Weather!.DaylightMinutes);
        Assert.InRange(earth.Weather!.DaylightMinutes, 7 * 60, 8 * 60); // janeiro em Oxford
        long ms = earth.CurrentDate.TotalMilliseconds;
        long dayMs = 24 * 3_600_000L, six = 6 * 3_600_000L, start = ms - ms % dayMs;
        Assert.Equal(ms % dayMs < six ? start + six : start + dayMs + six, HomeTending.NextSunriseMs(flat, ms)); // eixo reto: nasce às 6 h
        Assert.True(HomeTending.NextSunriseMs(earth, ms) > HomeTending.NextSunriseMs(flat, ms) + 3_600_000L);
    }

    [Fact]
    public void Planet_world_is_deterministic_survives_the_snapshot_and_changes_the_hash()
    {
        var planet = PlanetRules.Earth with { AxialTiltDeg = 40, Eccentricity = 0.05 };
        var (a, ca) = World(planet);
        var (b, cb) = World(planet);
        var (c, cc) = World(planet, seed: 4);
        var (d, cd) = World(null);
        ca.Run(a, 20 * 24);
        cb.Run(b, 20 * 24);
        cc.Run(c, 20 * 24);
        cd.Run(d, 20 * 24);

        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(c));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(d));
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(planet, restored.ClimateRules.Weather!.Planet);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(restored));
    }
}
