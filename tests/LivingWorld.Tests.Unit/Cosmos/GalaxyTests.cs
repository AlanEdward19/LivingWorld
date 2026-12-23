using LivingWorld.Domain.Cosmos;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: a galáxia por setores: endereço basta para refazer a estrela, a população bate com a vizinhança do Sol e nada fica guardado.</summary>
public sealed class GalaxyTests
{
    private static readonly CosmosWorld World = Of(new CosmosRules(), seed: 42);

    /// <summary>As estrelas geradas de um bloco de setores em volta do sistema de casa.</summary>
    private static IEnumerable<Star> Near(CosmosWorld world, int radius)
    {
        var c = world.Home.Star.Address.Sector;
        for (int x = -radius; x <= radius; x++)
            for (int y = -radius; y <= radius; y++)
                for (int z = -radius; z <= radius; z++)
                    foreach (var star in world.StarsIn(new SectorCoord(c.X + x, c.Y + y, c.Z + z))) yield return star;
    }

    [Fact]
    public void Every_star_is_rebuilt_identical_from_its_address()
    {
        foreach (var star in Near(World, 1))
            Assert.Equal(star, World.FindStar(star.Address.ToString()));
    }

    [Fact]
    public void Same_seed_same_galaxy_other_seed_other_galaxy()
    {
        var a = Near(World, 1).ToList();
        Assert.Equal(a, Near(Of(new CosmosRules(), seed: 42), 1).ToList());
        Assert.NotEqual(a, Near(Of(new CosmosRules(), seed: 43), 1).ToList());
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3.99999")]
    [InlineData("01.2.3.0")]
    [InlineData("nada")]
    [InlineData("")]
    [InlineData("1.2.3.-1")]
    public void An_address_that_does_not_exist_gives_nothing(string id) => Assert.Null(World.FindStar(id));

    [Fact]
    public void Solar_neighbourhood_has_the_published_density_and_mix_of_stars()
    {
        var stars = Near(World, 6).ToList();
        double perCubicLy = stars.Count / Math.Pow(13 * World.Rules.Galaxy.SectorLy, 3);
        Assert.InRange(perCubicLy, 0.002, 0.007); // 0,004 na vizinhança do Sol; o braço adensa e o vão esvazia
        double Share(Func<Star, bool> which) => stars.Count(which) / (double)stars.Count;
        Assert.InRange(Share(s => s.Kind == StarKind.Star && !s.Giant && s.Class == "M"), 0.60, 0.82); // RECONS: ~3 em 4
        Assert.InRange(Share(s => s.Kind == StarKind.Star && !s.Giant && s.Class == "G"), 0.02, 0.08);
        Assert.InRange(Share(s => s.Kind == StarKind.WhiteDwarf), 0.03, 0.09); // ~6%
        Assert.InRange(Share(s => s.Kind == StarKind.Neutron), 0.001, 0.01);
        Assert.InRange(Share(s => s.Kind == StarKind.BlackHole), 0.0002, 0.004);
        Assert.InRange(Share(s => s.Giant), 0.001, 0.01);
    }

    [Fact]
    public void Center_is_denser_than_the_neighbourhood_and_the_outside_is_empty()
    {
        var g = World.Rules.Galaxy;
        double center = Galaxy.Density(g, new Vec3(0, 0, 0)), sun = Galaxy.Density(g, World.Home.Star.PosLy);
        Assert.True(center > 20 * sun);
        Assert.Equal(0, Galaxy.Density(g, new Vec3(g.RadiusLy * 1.1, 0, 0)));
        Assert.InRange(Galaxy.EstimatedStars(g), 5e10, 4e11); // Via Láctea: 100 a 400 bilhões
    }

    [Fact]
    public void A_million_stars_are_addressable_and_the_universe_allocates_less_than_50_MB()
    {
        // tudo o que a leitura aloca (não só o que retém), na thread do teste: gera 1 milhão de estrelas do bojo e refaz algumas pelo id
        long before = GC.GetAllocatedBytesForCurrentThread();
        var world = Of(new CosmosRules(), seed: 9);
        long addressed = 0;
        double mass = 0;
        for (int x = 0; addressed < 1_000_000; x++)
            for (int y = 0; y < 20; y++)
            {
                var sector = new SectorCoord(x, y, 1);
                Star last = default;
                foreach (var star in world.StarsIn(sector)) { last = star; mass += star.MassSolar; addressed++; }
                Assert.Equal(last, world.FindStar(last.Address.ToString()));
            }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(mass / addressed, 0.2, 0.8);
        Assert.True(allocated < 50_000_000, $"{allocated / 1e6:F1} MB para {addressed} estrelas");
    }

    [Fact]
    public void Sun_like_star_lives_as_a_G_star_and_a_heavy_one_ends_as_a_black_hole()
    {
        var rules = new StellarRules();
        ulong rng = 1;
        var sun = Stars.Evolve(rules, default, default, 1, 4.6, ref rng);
        Assert.Equal(("G", StarKind.Star, false), (sun.Class, sun.Kind, sun.Giant));
        Assert.InRange(sun.TempK, 5700, 5850);
        Assert.Equal(StarKind.WhiteDwarf, Stars.Evolve(rules, default, default, 1, 12, ref rng).Kind);
        Assert.Equal(StarKind.Neutron, Stars.Evolve(rules, default, default, 12, 1, ref rng).Kind);
        Assert.Equal(StarKind.BlackHole, Stars.Evolve(rules, default, default, 40, 1, ref rng).Kind);
    }

    [Fact]
    public void Black_hole_geometry_matches_the_published_numbers()
    {
        Assert.InRange(BlackHoles.HorizonKm(1), 2.94, 2.96); // 2,95 km por massa solar
        // raio do Sol: 1,75 segundo de arco (Eddington, 1919)
        Assert.InRange(BlackHoles.DeflectionDeg(1, CosmosMath.SunRadiusKm) * 3600, 1.74, 1.76);
        var core = World.FindStar(CosmosWorld.CoreId)!.Value;
        Assert.InRange(core.RadiusKm, 12.1e6, 12.4e6); // Sgr A*
        Assert.InRange(BlackHoles.DiskPeakTempK(10, 1e-8), 2e6, 1.2e7); // binária de raios X: 0,2 a 1 keV
    }
}
