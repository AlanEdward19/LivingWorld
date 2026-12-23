using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: o Sistema Solar do cenário contra os números publicados (NASA Planetary Fact Sheet), e o planeta do mundo saindo de
/// <see cref="PlanetRules"/> sem segunda fonte.</summary>
public sealed class HomeSystemTests
{
    private static void Within1Percent(double published, double actual, string what) =>
        Assert.True(Math.Abs(actual / published - 1) < 0.01, $"{what}: {actual} contra {published} publicado");

    [Theory]
    // corpo, período sideral (dias), semieixo (km), gravidade (m/s²)
    [InlineData("home_world", 365.256, 149.598e6, 9.82)]
    [InlineData("home_world_moon", 27.3217, 384_400, 1.62)]
    [InlineData("home_mars", 686.980, 227.956e6, 3.73)]
    [InlineData("home_jupiter", 4332.589, 778.479e6, 25.92)]
    [InlineData("home_io", 1.769138, 421_800, 1.80)]
    [InlineData("home_titan", 15.945421, 1_221_870, 1.35)]
    public void Solar_system_bodies_match_the_published_period_distance_and_gravity(string id, double days, double axisKm, double gravity)
    {
        var body = SolarWorld().Home.Find(id)!;
        Within1Percent(days, body.Orbit.PeriodMs / (double)Day, id + " período");
        Within1Percent(axisKm, body.Orbit.SemiMajorAxisKm, id + " semieixo");
        Within1Percent(gravity, body.GravityMs2, id + " gravidade");
    }

    [Fact]
    public void Mars_opposition_of_2003_puts_mars_at_the_published_distance()
    {
        var home = SolarWorld().Home;
        long at = (long)(new DateTime(2003, 8, 27, 9, 51, 0, DateTimeKind.Utc) - Epoch).TotalMilliseconds;
        double km = (home.PositionKm(home.Find("home_mars")!, at) - home.PositionKm(home.Find("home_world")!, at)).Length;
        Within1Percent(55.76e6, km, "Terra a Marte em 27/8/2003"); // a menor distância em 60 mil anos
    }

    [Fact]
    public void World_planet_comes_from_planet_rules_and_the_cosmos_block_cannot_redeclare_it()
    {
        var planet = PlanetRules.Earth with { RadiusKm = 9000, YearDays = 700, AxialTiltDeg = 40, Eccentricity = 0.1 };
        var world = Of(new CosmosRules(), planet: planet).World;
        Assert.Equal(9000, world.RadiusKm);
        Assert.Equal(700 * Day, world.Orbit.PeriodMs);
        Assert.Equal(40, world.Spin.TiltDeg);
        Assert.Equal(0.1, world.Orbit.Eccentricity);

        var block = Solar();
        block["Cosmos"]!["Home"]!["World"]!["RadiusKm"] = 7000;
        Assert.Contains("RadiusKm", LivingWorld.Simulation.Cosmos.CosmosScenarioBlock.Load(block["Cosmos"]).Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(50)]
    public void The_sky_shows_the_season_the_engine_lives_even_after_decades(int year)
    {
        var cosmos = SolarWorld();
        var planet = SolarPlanet();
        for (int d = 0; d < 360; d += 9)
        {
            long noon = (year * 360L + d) * Day + Day / 2;
            var sun = cosmos.Home.PositionKm(cosmos.World, noon) * -1;
            var (lat, lon) = HomePlanet.SurfacePoint(cosmos.World.Spin, sun, noon);
            double declination = PlanetAstronomy.DeclinationTurns(planet, d + 0.5, 360) * 360;
            // tolerância declarada: 2° (equação do centro, que o eixo não acompanha) e meia hora de relógio de sol (equação do tempo)
            Assert.InRange(lat - declination, -2.0, 2.0);
            Assert.InRange(lon, -7.5, 7.5);
        }
    }

    [Fact]
    public void Moon_phase_in_the_sky_is_the_phase_the_engine_reads()
    {
        var cosmos = SolarWorld();
        var planet = SolarPlanet();
        var moon = cosmos.Home.Find("home_world_moon")!;
        for (int d = 0; d < 7300; d += 97)
        {
            double sun = cosmos.World.Orbit.MeanLongitudeTurns(d * Day) + 0.5;
            Assert.InRange(CosmosMath.Signed(moon.Orbit.MeanLongitudeTurns(d * Day) - sun - PlanetAstronomy.MoonPhaseTurns(planet, d)), -1e-4, 1e-4);
        }
    }

    [Fact]
    public void Kepler_solver_satisfies_its_equation_for_circles_and_for_comets()
    {
        foreach (double e in new[] { 0, 0.0167, 0.2, 0.6, 0.967, 0.9999 })
            for (double m = -0.5; m < 0.5; m += 0.013)
            {
                double x = KeplerOrbit.EccentricAnomalyTurns(m, e);
                Assert.InRange(x - e * DeterministicMath.SinTurns(x) / CosmosMath.TwoPi - m, -1e-12, 1e-12);
            }
    }

    [Fact]
    public void Earth_atmosphere_has_the_five_published_layers()
    {
        var air = SolarWorld().World.Atmosphere!;
        Assert.Equal(["troposphere", "stratosphere", "mesosphere", "thermosphere", "exosphere"], air.Layers.Select(l => l.Id));
        double[] tops = [12, 50, 85, 600, 10_000];
        for (int i = 0; i < tops.Length; i++) Within1Percent(tops[i], air.Layers[i].ToKm, air.Layers[i].Id);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.01)]
    [InlineData(-0.3)]
    [InlineData(123.4)]
    public void Arc_tangent_matches_the_library(double x) =>
        Assert.InRange(CosmosMath.AtanTurns(x) - Math.Atan(x) / (2 * Math.PI), -1e-14, 1e-14);

    [Fact]
    public void Short_series_match_the_engine_math()
    {
        for (double x = 1e-9; x < 1e12; x *= 3.7)
        {
            Assert.Equal(0, CosmosMath.Log(x) - DeterministicMath.Log(x), 13);
            double y = DeterministicMath.Log(x);
            Assert.InRange(CosmosMath.Exp(y) / DeterministicMath.Exp(y) - 1, -1e-14, 1e-14);
        }
    }
}
