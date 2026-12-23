using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#311: a tempestade que o mapa do planeta mostra é a que passa pela cidade.</summary>
[Trait("Speed", "Slow")]
public sealed class PlanetStormsInTheCityTests
{
    private static readonly PlanetClimate Climate = PlanetClimateEarthTests.Climate;
    private static readonly StormRules Rules = new();
    private static readonly PlanetWeather Weather = new(Climate, 7, 24, 360);

    private static PlanetSite Site(double lat, double lon) => SiteClimatology.SiteOf(Climate, lat, lon, 0, []);

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.4)]
    [InlineData(0.8)]
    public void Cyclone_days_are_wetter_and_the_month_keeps_its_mean(double share)
    {
        double near = PlanetStorms.WetFactor(true, share), clear = PlanetStorms.WetFactor(false, share);
        Assert.True(near > 1 && clear < 1 && clear >= 0);
        Assert.Equal(1, share * near + (1 - share) * clear, 10);
    }

    [Fact]
    public void Hurricane_over_the_city_brings_rain_and_wind_and_far_away_brings_nothing()
    {
        var (storm, day) = Enumerable.Range(0, 2000).SelectMany(d => Weather.StormsAt(d * 24.0 + 12).Select(s => (s.Storm, Day: d)))
            .First(x => x.Storm.Tropical && x.Storm.At(x.Day * 24.0 + 12) is { WindMs: > 45 });
        var eye = storm.At(day * 24.0 + 12)!.Value;
        var here = PlanetStorms.Passing(Weather, Rules, Site(eye.LatDeg, eye.LonDeg), day, 24);
        Assert.InRange(here.RainMm, 40, 400); // Lonfat et al. 2004: centenas de mm no dia perto do centro
        Assert.InRange(here.WindMs, 17, 90);
        var far = PlanetStorms.Passing(Weather, Rules, Site(-eye.LatDeg, eye.LonDeg + 180), day, 24);
        Assert.True(far.WindMs < here.WindMs / 2);
    }

    [Fact]
    public void Cyclones_visit_the_mid_latitudes_and_not_the_equator()
    {
        double[] north = PlanetStorms.CycloneShare(Weather, Rules, Site(52, 0), ScenarioRunner.DefaultCalendar);
        double[] equator = PlanetStorms.CycloneShare(Weather, Rules, Site(0, -60), ScenarioRunner.DefaultCalendar);
        Assert.InRange(north.Average(), 0.1, 0.9);
        Assert.True(equator.Average() < 0.02);
    }

    [Fact]
    public void The_day_with_storm_reaches_the_generator()
    {
        var rules = WeatherRules.Default;
        (double Wet, double Rain, double Wind) Run(WeatherGenerator.PlanetDay? planet)
        {
            var row = new WeatherRegionRow();
            var rng = new LivingWorld.Domain.Shared.WorldRng(5);
            double wet = 0, rain = 0, wind = 0;
            for (int d = 0; d < 720; d++)
            {
                ulong shared = rng.DeriveState(d), local = rng.DeriveState(10_000 + d), a = rng.DeriveState(20_000 + d), b = rng.DeriveState(30_000 + d);
                WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), d % 360 + 0.5, 30, 12, d == 0,
                    WeatherGenerator.ReadWind(ref a), WeatherGenerator.ReadWind(ref b), planet);
                rain += row.PrecipTenths / 10.0; wind += row.WindDecims / 10.0; if (row.Wet) wet++;
            }
            return (wet, rain, wind);
        }
        var plain = Run(null);
        Assert.Equal(plain, Run(new WeatherGenerator.PlanetDay(1, 0, 0))); // dia sem nada do planeta = o gerador de sempre
        Assert.True(Run(new WeatherGenerator.PlanetDay(1.6, 0, 0)).Wet > 1.2 * plain.Wet);
        var hurricane = Run(new WeatherGenerator.PlanetDay(1, 100, 40));
        Assert.True(hurricane.Rain > plain.Rain + 60_000 && hurricane.Wind > 2 * plain.Wind);
    }
}
