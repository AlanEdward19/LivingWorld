using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Tectonics;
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

    /// <summary>A chuva do mês é a do lugar, com os dias de ciclone mais molhados que os outros, também onde chove quase todo dia: aí o
    /// ganho do dia com ciclone bate no teto da chance, e a média caía ~17%.</summary>
    [Theory]
    [InlineData(9, 0.05)]
    [InlineData(9, 0.4)]
    [InlineData(20, 0.4)]
    [InlineData(26, 0.6)]
    public void Cyclone_days_are_wetter_and_the_place_keeps_its_rain(double wetDays, double share)
    {
        var rules = WeatherRules.Default with { WetDaysPerMonth = [.. Enumerable.Repeat(wetDays, 12)], RainMmPerMonth = [.. Enumerable.Repeat(10 * wetDays, 12)] };
        var sky = new LivingWorld.Domain.Shared.WorldRng(11);
        bool Near(int day) { ulong s = sky.DeriveState(day / 2); return LivingWorld.Domain.Shared.WorldRng.NextDouble(ref s) < share; } // passa em 2 dias
        const int years = 200;
        var plain = Run(rules, 360 * years, _ => null);
        var stormy = Run(rules, 360 * years, d => new WeatherGenerator.PlanetDay(Near(d), Near(d - 1), share, 0, 0));
        double normal = wetDays / (365 / 12.0);
        Assert.InRange(plain.Wet.Average(w => w ? 1.0 : 0) / normal, 0.97, 1.03);
        Assert.InRange(stormy.Wet.Average(w => w ? 1.0 : 0) / normal, 0.97, 1.03);
        Assert.InRange(stormy.Rain / plain.Rain, 0.95, 1.05);
        double On(bool near) => Enumerable.Range(0, stormy.Wet.Length).Where(d => Near(d) == near).Average(d => stormy.Wet[d] ? 1.0 : 0);
        Assert.True(On(true) > On(false) + 0.1, $"com ciclone {On(true):F2}, sem {On(false):F2}");
    }

    private static (bool[] Wet, double Rain, double Wind) Run(WeatherRules rules, int days, Func<int, WeatherGenerator.PlanetDay?> planet)
    {
        var row = new WeatherRegionRow();
        var rng = new LivingWorld.Domain.Shared.WorldRng(5);
        var wet = new bool[days];
        double rain = 0, wind = 0;
        for (int d = 0; d < days; d++)
        {
            ulong shared = rng.DeriveState(d), local = rng.DeriveState(1_000_000 + d), a = rng.DeriveState(2_000_000 + d), b = rng.DeriveState(3_000_000 + d);
            WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), d % 360 + 0.5, 30, 12, d == 0,
                WeatherGenerator.ReadWind(ref a), WeatherGenerator.ReadWind(ref b), planet: planet(d));
            rain += row.PrecipTenths / 10.0; wind += row.WindDecims / 10.0; wet[d] = row.Wet;
        }
        return (wet, rain, wind);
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

    /// <summary>#875: o anel do olho, a queda do vento e a da chuva são dado; escritos com o valor padrão dão a mesma conta, e sem eles nada novo se grava.</summary>
    [Fact]
    public void Shape_of_the_hurricane_is_data_and_the_default_is_the_old_number()
    {
        var (storm, day) = Enumerable.Range(0, 2000).SelectMany(d => Weather.StormsAt(d * 24.0 + 12).Select(s => (s.Storm, Day: d)))
            .First(x => x.Storm.Tropical && x.Storm.At(x.Day * 24.0 + 12) is { WindMs: > 45 });
        var eye = storm.At(day * 24.0 + 12)!.Value;
        (double Rain, double Wind) With(StormRules rules)
        {
            var (_, rain, wind) = PlanetStorms.Passing(Weather, rules, Site(eye.LatDeg + 1.5, eye.LonDeg), day, 24);
            return (rain, wind);
        }
        var plain = With(Rules);
        Assert.Equal(plain, With(Rules with { TropicalEyeRingKm = 50, TropicalWindFalloff = 0.6, TropicalRainFalloffKm = 150 }));
        Assert.True(With(Rules with { TropicalEyeRingKm = 120 }).Wind > plain.Wind);
        Assert.True(With(Rules with { TropicalWindFalloff = 1.2 }).Wind < plain.Wind);
        Assert.True(With(Rules with { TropicalRainFalloffKm = 400 }).Rain > plain.Rain);
        string saved = System.Text.Json.JsonSerializer.Serialize(Rules) + System.Text.Json.JsonSerializer.Serialize(new SettlementRules());
        foreach (string field in new[] { "EyeRing", "Falloff", "Step" }) Assert.DoesNotContain(field, saved, StringComparison.Ordinal);
    }

    [Fact]
    public void Cyclones_visit_the_mid_latitudes_and_not_the_equator()
    {
        double[] north = PlanetStorms.Expected(Weather, Rules, Site(52, 0), ScenarioRunner.DefaultCalendar).CycloneShare;
        double[] equator = PlanetStorms.Expected(Weather, Rules, Site(0, -60), ScenarioRunner.DefaultCalendar).CycloneShare;
        Assert.InRange(north.Average(), 0.1, 0.9);
        Assert.True(equator.Average() < 0.02);
    }

    /// <summary>Numa costa em que um terço da chuva é de furacão, a chuva do ano (a comum mais a deles) continua a do lugar no planeta.</summary>
    [Fact]
    public void Hurricane_coast_keeps_the_rain_of_the_place()
    {
        var calendar = ScenarioRunner.DefaultCalendar;
        var planet = PlanetRules.Earth with { Tectonics = TectonicsRules.Earth with { SiteLongitudeDeg = 150 }, Atmosphere = new() };
        var rules = CityClimatology.Apply(ClimateRules.Default with { Weather = WeatherRules.Default with { LatitudeDeg = -21, Planet = planet } }, 9, calendar, null)!.Weather!;
        var state = PlanetClimates.Of(planet, 9)!;
        var weather = state.WeatherFor(calendar);
        double expected = SiteClimatology.Of(state.Climate, rules.Site!.LatitudeDeg, rules.Site.LongitudeDeg, rules.Site.ElevationM, calendar).RainMmPerMonth.Sum();
        const int years = 24;
        double tropical = 0;
        var city = Run(rules, 360 * years, d =>
        {
            var today = PlanetStorms.DayOf(weather, rules, calendar, d, d % 360 + 0.5);
            tropical += today.RainMm;
            return today;
        });
        Assert.True(tropical / years > 0.2 * expected, $"furacão: {tropical / years:F0} mm/ano de {expected:F0}");
        Assert.InRange(city.Rain / years / expected, 0.88, 1.12);
    }

    [Fact]
    public void The_day_with_storm_reaches_the_generator()
    {
        var rules = WeatherRules.Default;
        var plain = Run(rules, 720, _ => null);
        var calm = Run(rules, 720, _ => new WeatherGenerator.PlanetDay(false, false, 0, 0, 0));
        Assert.Equal(plain.Wet, calm.Wet); // dia sem nada do planeta = o gerador de sempre
        Assert.Equal((plain.Rain, plain.Wind), (calm.Rain, calm.Wind));
        var hurricane = Run(rules, 720, _ => new WeatherGenerator.PlanetDay(false, false, 0, 100, 40));
        Assert.True(hurricane.Rain > plain.Rain + 60_000 && hurricane.Wind > 2 * plain.Wind);
    }

    /// <summary>O furacão tem o núcleo quente e quase não faz granizo: só a chuva comum do dia derruba o grão. Antes todo dia de furacão com
    /// média de 12 °C contava como granizo e levava 15% da lavoura em pé.</summary>
    [Fact]
    public void Hurricane_rain_is_not_hail()
    {
        int Hail(WeatherRules rules, WeatherGenerator.PlanetDay? planet)
        {
            var row = new WeatherRegionRow();
            var rng = new LivingWorld.Domain.Shared.WorldRng(5);
            int hail = 0;
            for (int d = 0; d < 3600; d++)
            {
                ulong shared = rng.DeriveState(d), local = rng.DeriveState(1_000_000 + d);
                WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), d % 360 + 0.5, 30, 12, d == 0, planet: planet);
                if (row.Hail) hail++;
            }
            return hail;
        }
        var hurricane = new WeatherGenerator.PlanetDay(false, false, 0, 100, 40);
        Assert.True(Hail(WeatherRules.Default, null) > 0);
        Assert.Equal(0, Hail(WeatherRules.Default with { RainMmPerMonth = [.. Enumerable.Repeat(1.0, 12)] }, hurricane));
    }

    /// <summary>A safra normal da costa dos furacões conta com eles: a chuva deles está fora da do mês, então medida sem eles todo ano era
    /// chuvoso demais (−0,13 desvio, e 12% mais incerto). Chuva de furacão exagerada para a diferença aparecer: poucos vêm na primavera.</summary>
    [Fact]
    public void Normal_crop_of_a_hurricane_coast_counts_the_hurricanes()
    {
        const double lat = 21, lon = 120;
        const ulong seed = 7;
        var calendar = ScenarioRunner.DefaultCalendar;
        var planet = PlanetRules.Earth with { Tectonics = TectonicsRules.Earth with { SiteLongitudeDeg = lon }, Atmosphere = new() { Storms = new() { TropicalRainMmPerMs = 40 } } };
        var climate = CityClimatology.Apply(ClimateRules.Default with { Weather = WeatherRules.Default with { LatitudeDeg = lat, Planet = planet } }, seed, calendar, null)!;
        var rules = climate.Weather!;
        var weather = PlanetClimates.Of(planet, seed)!.WeatherFor(calendar);
        var row = new WeatherRegionRow();
        var rng = new LivingWorld.Domain.Shared.WorldRng(180);
        const int years = 200;
        var z = new List<double>();
        for (int y = 0; y < years; y++)
        {
            ulong ys = rng.DeriveState(y);
            WeatherGenerator.NewYear(climate, row, WeatherGenerator.Read(ref ys).TempNormal, WeatherGenerator.Read(ref ys).TempNormal, y == 0);
            for (int d = 0; d < rules.CropFactorMonth * 30; d++)
            {
                double doy = rules.SeasonalDay(d + 0.5, 360);
                long n = y * 360L + d;
                ulong shared = rng.DeriveState(1_000_000L + n), local = rng.DeriveState(1_000_000_000L + n), a = rng.DeriveState(2_000_000_000L + n), b = rng.DeriveState(3_000_000_000L + n);
                var p = PlanetStorms.DayOf(weather, rules, calendar, (y + 50) * 360L + (int)doy, doy);
                WeatherGenerator.Step(rules, row, WeatherGenerator.Read(ref shared), WeatherGenerator.Read(ref local), doy, 30, 12, y == 0 && d == 0,
                    WeatherGenerator.ReadWind(ref a), WeatherGenerator.ReadWind(ref b), planet: p);
            }
            z.Add((WeatherGenerator.CropIndex(rules, row) - rules.CropIndexMean) / rules.CropIndexSd);
        }
        double mean = z.Average(), sd = Math.Sqrt(z.Average(v => v * v) - mean * mean);
        Assert.InRange(mean, -0.06, 0.06);
        Assert.InRange(sd, 0.94, 1.06);
    }

    /// <summary>#966: o vento do ciclone chega à cidade. Dias de vendaval por ano contra os da Irlanda (Met Éireann: Valentia 9, Dublin 8, Shannon 7,
    /// Claremorris 5), do interior da Inglaterra (menos de 6) e de lugares sem ele.</summary>
    [Theory]
    [InlineData("Valentia", 51.9, -10.2, 3, 14)]
    [InlineData("Dublin", 53.4, -6.2, 3, 14)]
    [InlineData("Shannon", 52.7, -8.9, 3, 14)]
    [InlineData("Claremorris", 53.7, -9, 3, 14)]
    [InlineData("Birmingham", 52.5, -1.9, 0.5, 6)]
    [InlineData("Paris", 48.9, 2.4, 0, 3)]
    [InlineData("Cairo", 30, 31.2, 0, 0.2)]
    public void Midlatitude_cyclones_bring_the_gales_of_the_temperate_coast(string place, double lat, double lon, double least, double most)
    {
        const int Years = 10;
        var rules = new StormRules { Gale = new GaleRules { CycloneWindShare = 1 } };
        PlanetWeather windy = new(Climate, 7, 24, 360, rules), silent = new(Climate, 7, 24, 360, new StormRules { Gale = new GaleRules() });
        var site = Site(lat, lon);
        double Days(PlanetWeather weather) => (PlanetStorms.WindsFrom(weather, site, 0, 24 * 360 * Years, 17.2) ?? []).Chunk(24).Count(d => d.Max() >= 17.2) / (double)Years;
        double days = Days(windy);
        Assert.True(days >= least && days <= most, $"{place}: {days} dias por ano");
        Assert.True(Days(silent) <= 0.3, "sem o campo, só o furacão");
        for (int day = 0; day < 360; day++) // o tempo do dia vê o mesmo vento, e a chuva não muda
        {
            var (a, b) = (PlanetStorms.Passing(windy, rules, site, day, 24), PlanetStorms.Passing(silent, silent.Storms!, site, day, 24));
            Assert.Equal((b.CycloneNear, b.RainMm), (a.CycloneNear, a.RainMm));
            Assert.True(a.WindMs == b.WindMs || a.WindMs >= 17.2 && PlanetStorms.WindsFrom(windy, site, day * 24, 24, 17.2) is not null);
        }
    }
}
