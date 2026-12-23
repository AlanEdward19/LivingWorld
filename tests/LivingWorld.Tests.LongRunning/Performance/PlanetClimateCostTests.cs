using System.Diagnostics;
using System.Globalization;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Ocean;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#311 e #312: custo de gerar o clima da Terra (180 × 90, 12 meses, com oceano) e de responder uma hora do tempo do planeta.
/// A geração roda uma vez por mundo carregado com <c>Planet.Atmosphere</c>, nunca no tick. Mediana de 3; teto folgado só para pegar
/// regressão de ordem de grandeza. <c>LW_PLANET_CLIMATE_COST_OUT</c> grava as medianas (ms): geração, hora do tempo, clima da cidade ao carregar, e os MB de um planeta guardado.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Measure")]
[Trait("Category", "Timing")] // mede tempo de relógio: fase quieta do verify.sh
public class PlanetClimateCostTests
{
    [Fact]
    public void Generating_the_earth_climate_and_asking_one_hour_record_the_median_of_three_runs()
    {
        var planet = PlanetRules.Earth;
        var geography = PlanetGeography.FromTectonics(PlanetTectonics.Generate(TectonicsRules.Earth, planet.RadiusKm, 42), planet);
        PlanetClimate climate = PlanetClimate.Generate(geography, planet, AtmosphereRules.Earth, OceanRules.Earth); // aquece o JIT
        double generate = Median(() => climate = PlanetClimate.Generate(geography, planet, AtmosphereRules.Earth, OceanRules.Earth));
        var weather = new PlanetWeather(climate, 42, 24, 360);
        weather.GridAt(1000);
        double hour = 50_000, ask = Median(() => weather.GridAt(hour += 5_000)); // cada hora longe da outra: sem reaproveitar tempestade
        ulong seed = 100; // semente nova a cada vez: inclui gerar o planeta, os ciclones da cidade e a safra normal
        var city = ClimateRules.Default with { Weather = WeatherRules.Default with { Planet = planet with { Tectonics = TectonicsRules.Earth, Atmosphere = new(), Ocean = new() } } };
        double load = Median(() => CityClimatology.Apply(city, ++seed, ScenarioRunner.DefaultCalendar, null));
        long before = GC.GetTotalMemory(forceFullCollection: true);
        var kept = PlanetClimates.Of(city.Weather!.Planet with { }, 99)!;
        kept.WeatherFor(ScenarioRunner.DefaultCalendar).StormsBetween(0, 360 * 24);
        double megabytes = (GC.GetTotalMemory(forceFullCollection: true) - before) / 1048576.0;
        GC.KeepAlive(kept);
        Assert.True(megabytes < 60, $"um planeta guardado ocupa {megabytes:F1} MB");
        Assert.True(load < 10_000, $"o clima da cidade levou {load:F0} ms (mediana)");
        Assert.True(generate < 5000, $"clima da Terra levou {generate:F0} ms (mediana)");
        Assert.True(ask < 200, $"uma hora do tempo levou {ask:F0} ms (mediana)");
        if (Environment.GetEnvironmentVariable("LW_PLANET_CLIMATE_COST_OUT") is { } path)
            File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture, $"{generate:F1},{ask:F2},{load:F1},{megabytes:F1}"));
    }

    private static double Median(Action run)
    {
        var samples = new double[3];
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            run();
            samples[i] = watch.Elapsed.TotalMilliseconds;
        }
        Array.Sort(samples);
        return samples[1];
    }
}
