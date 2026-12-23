using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Ocean;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#311: a Terra contra valores publicados. Temperatura por latitude: NOAA/NCEP (médias de longo prazo do ar à superfície);
/// chuva por latitude e total: GPCP v2.3 (~990 mm/ano no planeta, Adler et al. 2018); cinturões e desertos: Peel et al. 2007. A
/// folga é a do modelo (duas dimensões, sem previsão do tempo): declarada em cada teste e em <c>docs/domain/planet-atmosphere.md</c>.</summary>
public sealed class PlanetClimateEarthTests
{
    internal static readonly PlanetGeography Earth = EarthGeography.Create();
    internal static readonly PlanetClimate Climate = PlanetClimate.Generate(Earth, PlanetRules.Earth, AtmosphereRules.Earth, OceanRules.Earth);

    private static double[] Field(Func<int, double> of) => [.. Enumerable.Range(0, Earth.Count).Select(of)];

    /// <summary>Média da faixa de 10° em volta da latitude, em terra ou em tudo.</summary>
    private static double Band(Func<int, double> of, double lat, bool landOnly = false)
    {
        double sum = 0;
        int n = 0;
        for (int row = Earth.RowOf(lat + 4.9); row <= Earth.RowOf(lat - 4.9); row++)
            for (int i = row * Earth.Width; i < (row + 1) * Earth.Width; i++)
                if (!landOnly || Earth.Land[i]) { sum += of(i); n++; }
        return sum / n;
    }

    private static Biome At(double lat, double lon) => Climate.BiomeAt(Earth.IndexOf(lat, lon));

    [Fact]
    public void Global_means_of_temperature_and_rain_match_the_published_ones()
    {
        Assert.InRange(Earth.AreaMean(Field(Climate.AnnualTemperatureC)), 13.9 - 1.5, 13.9 + 1.5);
        Assert.InRange(Earth.AreaMean(Field(Climate.AnnualRainMm)), 990 * 0.85, 990 * 1.15);
    }

    [Theory]
    [InlineData(55, 1.5)]
    [InlineData(45, 9)]
    [InlineData(35, 17)]
    [InlineData(25, 23.7)]
    [InlineData(5, 26.5)]
    [InlineData(-5, 26)]
    [InlineData(-25, 20.8)]
    [InlineData(-35, 15)]
    [InlineData(-45, 9.7)]
    [InlineData(-55, 2.7)]
    public void Temperature_by_latitude_is_within_four_degrees_of_the_observed(double lat, double observed) =>
        Assert.InRange(Band(Climate.AnnualTemperatureC, lat), observed - 4, observed + 4);

    [Fact]
    public void Deserts_sit_near_thirty_degrees_and_the_equator_is_the_wettest_land()
    {
        Assert.InRange(Climate.HadleyEdgeDeg, 27, 34);
        double equator = Band(Climate.AnnualRainMm, 0, landOnly: true);
        foreach (int side in new[] { 1, -1 })
        {
            double[] lats = [5, 15, 25, 35, 45];
            double driest = lats.MinBy(l => Band(Climate.AnnualRainMm, side * l, landOnly: true));
            Assert.InRange(driest, 15, 35);
            Assert.True(equator > 1.8 * Band(Climate.AnnualRainMm, side * 25, landOnly: true), $"lado {side}");
        }
        // metade ou mais do deserto quente entre 15° e 35°
        int hot = 0, inBelt = 0;
        for (int i = 0; i < Earth.Count; i++)
            if (Climate.BiomeAt(i) == Biome.HotDesert)
            {
                hot++;
                if (Math.Abs(Earth.LatitudeOf(i / Earth.Width)) is >= 15 and <= 35) inBelt++;
            }
        Assert.True(hot > 100 && inBelt >= 0.75 * hot, $"{inBelt} de {hot}");
    }

    [Fact]
    public void Known_places_have_their_biome()
    {
        Assert.Equal(Biome.HotDesert, At(24, 5));     // Saara
        Assert.Equal(Biome.HotDesert, At(23, 47));    // Arábia
        Assert.Contains(At(0, 20), new[] { Biome.TropicalRainforest, Biome.TropicalSeasonalForest }); // Congo (Bornéu sai savana: erro conhecido, no doc)
        Assert.Contains(At(-3, -60), new[] { Biome.TropicalRainforest, Biome.TropicalSeasonalForest }); // Amazônia
        Assert.Equal(Biome.BorealForest, At(61, 100)); // Sibéria
        Assert.Contains(At(43, 108), new[] { Biome.ColdDesert, Biome.Steppe }); // Gobi
        Assert.Equal(Biome.IceSheet, At(-85, 0));
        Assert.Equal(Biome.IceSheet, At(75, -40));    // Groenlândia
        Assert.Contains(At(52, 10), new[] { Biome.TemperateForest, Biome.TemperateRainforest }); // Europa central
    }

    [Fact]
    public void Trade_winds_blow_from_the_east_and_the_westerlies_from_the_west()
    {
        double Wind(double lat) => Band(i => Enumerable.Range(0, 12).Average(m => Climate.WindMs(i, m).East), lat);
        Assert.InRange(Wind(15), -9, -2);
        Assert.InRange(Wind(-15), -9, -2);
        Assert.InRange(Wind(45), 2, 9);
        Assert.InRange(Wind(-45), 2, 9);
    }

    [Fact]
    public void Monsoon_brings_the_summer_rain_and_turns_the_wind_in_south_asia()
    {
        int india = Earth.IndexOf(19, 75);
        double summer = Enumerable.Range(4, 6).Sum(m => Climate.RainMmPerDayAt(india, m)), year = Enumerable.Range(0, 12).Sum(m => Climate.RainMmPerDayAt(india, m));
        Assert.True(summer / year > 0.7, $"{summer / year:F2} da chuva entre maio e outubro");
        Assert.True(Climate.WindMs(india, 6).North > 0 && Climate.WindMs(india, 0).North < 0, "vento do mar no verão, da terra no inverno");
    }

    [Fact]
    public void Continental_interiors_swing_more_than_the_coast()
    {
        double Swing(double lat, double lon) => Climate.TemperatureC(Earth.IndexOf(lat, lon), 6) - Climate.TemperatureC(Earth.IndexOf(lat, lon), 0);
        Assert.True(Swing(55, 60) > 1.7 * Swing(53, -8), $"{Swing(55, 60):F1} × {Swing(53, -8):F1}");
        Assert.InRange(Swing(55, 38), 20, 34); // Moscou ~26
    }

    [Fact]
    public void Mid_latitude_west_coast_is_cooler_and_drier_than_the_east_coast_and_the_current_is_why()
    {
        var still = PlanetClimate.Generate(Earth, PlanetRules.Earth, AtmosphereRules.Earth, OceanRules.Earth with { UpwellingColderC = 0, GyreDepthM = 5000 });
        // Califórnia × Carolina, Namíbia × Moçambique, Chile × Brasil: observado 5 a 8 °C (NOAA OISST); o modelo fica entre 3 e 9
        foreach (var (name, lat, west, east) in new[] { ("Pacífico × Atlântico N", 33.0, -122.0, -72.0), ("África S", -27.0, 13.0, 35.0), ("América S", -27.0, -73.0, -45.0) })
        {
            double Contrast(PlanetClimate c) => c.AnnualTemperatureC(Earth.IndexOf(lat, east)) - c.AnnualTemperatureC(Earth.IndexOf(lat, west));
            Assert.InRange(Contrast(Climate), 2, 11);
            Assert.True(Contrast(Climate) > Contrast(still) + 1, $"{name}: {Contrast(Climate):F1} com corrente, {Contrast(still):F1} sem");
            Assert.True(Climate.AnnualRainMm(Earth.IndexOf(lat, east)) > 1.5 * Climate.AnnualRainMm(Earth.IndexOf(lat, west)), $"chuva, {name}");
        }
    }

    [Fact]
    public void Fishing_grounds_sit_on_the_published_upwelling_coasts()
    {
        double Near(double lat, double lon) // a melhor água a até uma célula do ponto da costa
        {
            int row = Earth.RowOf(lat), col = Earth.IndexOf(lat, lon) % Earth.Width;
            double best = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++) best = Math.Max(best, Climate.UpwellingM2PerS((row + dy) * Earth.Width + (col + dx + Earth.Width) % Earth.Width));
            return best;
        }
        // os quatro sistemas de ressurgência da borda leste (Chavez e Messié 2009) contra a borda oeste das mesmas bacias
        double peru = Near(-13, -77), canary = Near(23, -17), california = Near(36, -122), benguela = Near(-25, 14);
        double brazil = Near(-15, -38), japan = Near(35, 141), carolina = Near(35, -75);
        double richest = new[] { brazil, japan, carolina }.Max();
        Assert.All(new[] { peru, canary, california, benguela }, x => Assert.True(x > 0.1, $"Peru {peru:F2}, Canárias {canary:F2}, Califórnia {california:F2}, Benguela {benguela:F2}"));
        Assert.True(new[] { peru, canary, california, benguela }.Average() > 2 * richest, $"borda oeste até {richest:F2}");
    }

    [Fact]
    public void Same_rules_give_the_same_planet_bit_for_bit() =>
        Assert.Equal(Climate.ContentHash(),
            PlanetClimate.Generate(EarthGeography.Create(), PlanetRules.Earth, AtmosphereRules.Earth, OceanRules.Earth).ContentHash());
}
