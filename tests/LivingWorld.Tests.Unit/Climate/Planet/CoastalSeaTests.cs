using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Ocean;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#312: a maré vem da lua e da forma da costa; o peixe, da ressurgência.</summary>
public sealed class CoastalSeaTests
{
    private const int W = 180, H = 90;
    private const double Gravity = 9.81;

    /// <summary>Costa reta norte–sul em 0° de longitude (terra a leste), com plataforma de tantas células e tantos metros.</summary>
    private static PlanetGeography Coast(int shelfCells, double shelfDepthM)
    {
        var elevation = new double[W * H];
        for (int row = 0; row < H; row++)
            for (int col = 0; col < W; col++)
                elevation[row * W + col] = col >= W / 2 ? 200 : col >= W / 2 - shelfCells ? -shelfDepthM : -4000;
        return new PlanetGeography(W, H, elevation, PlanetRules.Earth);
    }

    private static double Range(PlanetGeography g, PlanetRules planet, int col = W / 2 - 1) =>
        CoastalSea.SpringTideRangeM(g, planet, OceanRules.Earth, Gravity, H / 2 * W + col);

    [Fact]
    public void Main_tide_has_the_published_period()
    {
        Assert.InRange(CoastalSea.TidePeriodHours(PlanetRules.Earth), 12.40, 12.44); // M2: 12,42 h
        Assert.Equal(12, CoastalSea.TidePeriodHours(PlanetRules.Earth with { Moon = null }));
    }

    [Fact]
    public void Wide_shallow_shelf_amplifies_the_tide_and_a_narrow_one_does_not()
    {
        double open = Range(Coast(1, 100), PlanetRules.Earth, 20), narrow = Range(Coast(1, 100), PlanetRules.Earth), wide = Range(Coast(2, 150), PlanetRules.Earth);
        Assert.InRange(open, 0.4, 1.2);  // oceano aberto: ~0,5 a 1 m
        Assert.InRange(narrow, open, 2.5);
        Assert.True(wide > 2 * narrow, $"larga {wide:F1} m × estreita {narrow:F1} m");
        Assert.InRange(wide, 3, 17); // teto: baía de Fundy, ~16 m
    }

    [Fact]
    public void Moon_makes_the_tide_and_its_phase_changes_it()
    {
        var g = Coast(1, 100);
        double with = Range(g, PlanetRules.Earth), without = Range(g, PlanetRules.Earth with { Moon = null });
        Assert.InRange(with / without, 2.5, 4.5); // lua ≈ 2,2 vezes o sol
        // sizígia × quadratura: a mesma conta da astronomia (#309) modula a costa
        double month = PlanetRules.Earth.Moon!.SynodicPeriodDays;
        double[] phases = [.. Enumerable.Range(0, 60).Select(k => PlanetAstronomy.TideRange(PlanetRules.Earth, k * month / 60))];
        Assert.True(phases.Max() > 1.8 * phases.Min());
    }

    [Fact]
    public void Upwelling_and_tide_feed_the_fish_up_to_the_limit()
    {
        double still = CoastalSea.FisheryFactor(OceanRules.Earth, 0, 0), coast = CoastalSea.FisheryFactor(OceanRules.Earth, 0, 2), rich = CoastalSea.FisheryFactor(OceanRules.Earth, 1.5, 2);
        Assert.Equal(1, still);
        Assert.InRange(coast, 1.05, 1.5);
        Assert.True(rich > 1.8 * coast);
        Assert.Equal(OceanRules.Earth.MaxFisheryFactor, CoastalSea.FisheryFactor(OceanRules.Earth, 1000, 10));
    }
}
