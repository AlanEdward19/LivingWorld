using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Ocean;
using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#311: cada efeito some quando a causa some: planetas de mentira, uma coisa trocada por vez.</summary>
public sealed class PlanetClimateCausesTests
{
    private const int W = 90, H = 45;

    /// <summary>Um continente entre −60° e 60° de longitude, de polo a polo, com ou sem serra norte–sul no meio dele.</summary>
    private static PlanetGeography Continent(PlanetRules planet, double ridgeM, double ridgeLon = -40)
    {
        var elevation = new double[W * H];
        for (int row = 0; row < H; row++)
            for (int col = 0; col < W; col++)
            {
                double lon = -180 + (col + 0.5) * 360.0 / W;
                elevation[row * W + col] = Math.Abs(lon) > 60 ? -4000 : Math.Abs(lon - ridgeLon) <= 4 ? 200 + ridgeM : 200;
            }
        return new PlanetGeography(W, H, elevation, planet);
    }

    private static PlanetClimate Of(PlanetGeography g, PlanetRules planet, AtmosphereRules? air = null) =>
        PlanetClimate.Generate(g, planet, air ?? AtmosphereRules.Earth, OceanRules.Earth);

    [Fact]
    public void Mountain_makes_a_wet_windward_side_and_a_dry_lee_and_without_it_there_is_no_shadow()
    {
        var planet = PlanetRules.Earth;
        PlanetClimate flat = Of(Continent(planet, 0), planet), ridge = Of(Continent(planet, 3000), planet);
        // a 45° o vento vem do oeste: barlavento em −46°, sotavento em −34°
        double Rain(PlanetClimate c, double lon) => c.AnnualRainMm(c.Geography.IndexOf(45, lon));
        Assert.True(Rain(ridge, -42) > 1.3 * Rain(flat, -42), $"barlavento {Rain(ridge, -42):F0} × {Rain(flat, -42):F0}");
        Assert.True(Rain(ridge, -30) < 0.8 * Rain(flat, -30), $"sotavento {Rain(ridge, -30):F0} × {Rain(flat, -30):F0}");
        Assert.True(Rain(ridge, -42) > 2 * Rain(ridge, -30));
    }

    [Fact]
    public void Slower_spin_widens_the_hadley_cell_and_moves_the_westerlies_poleward()
    {
        PlanetRules earth = PlanetRules.Earth, slow = earth with { DayHours = 48, YearDays = earth.YearDays / 2 };
        PlanetClimate a = Of(Continent(earth, 0), earth), b = Of(Continent(slow, 0), slow);
        Assert.True(b.HadleyEdgeDeg > 1.7 * a.HadleyEdgeDeg);
        // onde o alísio (de leste) dá lugar ao vento de oeste no mar: a borda da célula, em cima do cinturão seco
        double Edge(PlanetClimate c) => Enumerable.Range(3, 18).Select(k => k * 4.0).First(lat =>
            Enumerable.Range(0, W).Where(col => !c.Geography.Land[c.Geography.RowOf(lat) * W + col])
                .Average(col => Enumerable.Range(0, 12).Average(m => c.WindMs(c.Geography.RowOf(lat) * W + col, m).East)) > 0);
        Assert.InRange(Edge(a), 24, 40);
        Assert.True(Edge(b) > Edge(a) + 12, $"{Edge(a)}° → {Edge(b)}°");
    }

    [Fact]
    public void Straight_axis_has_no_seasons_and_more_carbon_dioxide_warms()
    {
        PlanetRules straight = PlanetRules.Earth with { AxialTiltDeg = 0, Eccentricity = 0 };
        var g = Continent(straight, 0);
        var c = Of(g, straight);
        for (int i = 0; i < g.Count; i += 7) Assert.InRange(c.TemperatureC(i, 6) - c.TemperatureC(i, 0), -0.2, 0.2);
        var warm = Of(g, straight, AtmosphereRules.Earth with { Co2Ppm = 560 });
        double Mean(PlanetClimate x) => g.AreaMean([.. Enumerable.Range(0, g.Count).Select(x.AnnualTemperatureC)]);
        Assert.InRange(Mean(warm) - Mean(c), 1.0, 6.0); // sensibilidade publicada: 2,5 a 4 °C por dobro (IPCC AR6)
    }

    [Fact]
    public void Rules_outside_physical_limits_name_the_field()
    {
        var planet = PlanetRules.Earth with { Tectonics = TectonicsRules.Earth };
        Assert.Null(PlanetClimate.Validate(planet with { Atmosphere = AtmosphereRules.Earth, Ocean = OceanRules.Earth }));
        Assert.StartsWith("Atmosphere.LapseRateCPerKm", PlanetClimate.Validate(planet with { Atmosphere = AtmosphereRules.Earth with { LapseRateCPerKm = -3 } }));
        Assert.StartsWith("Atmosphere.Storms.LandDecayPerHour", PlanetClimate.Validate(planet with { Atmosphere = AtmosphereRules.Earth with { Storms = new StormRules { LandDecayPerHour = double.NaN } } }));
        Assert.StartsWith("Ocean.MixedLayerM", PlanetClimate.Validate(planet with { Atmosphere = AtmosphereRules.Earth, Ocean = OceanRules.Earth with { MixedLayerM = 0 } }));
        Assert.StartsWith("Atmosphere: precisa de Tectonics", PlanetClimate.Validate(PlanetRules.Earth with { Atmosphere = AtmosphereRules.Earth }));
        Assert.StartsWith("Ocean: precisa de Atmosphere", PlanetClimate.Validate(planet with { Ocean = OceanRules.Earth }));
    }
}
