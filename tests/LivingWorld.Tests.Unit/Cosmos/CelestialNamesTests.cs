using LivingWorld.Domain.Cosmos;
using LivingWorld.Tests.Shared.Cities;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688: o céu que o jogador abre a partir do menu tem o que ver, e cada astro tem nome.</summary>
public sealed class CelestialNamesTests
{
    private static CosmosWorld Menu(ulong seed) => new(MenuWorlds.Load("vila-pequena", seed).World.CosmosRules!, seed,
        LivingWorld.Domain.Astronomy.PlanetRules.Earth, LivingWorld.Domain.Astronomy.PlanetAstronomy.Calendar(LivingWorld.Domain.Astronomy.PlanetRules.Earth));

    [Fact]
    public void A_menu_world_has_asteroids_a_ringed_giant_past_the_snow_line_an_ice_belt_and_a_black_hole_in_reach()
    {
        var cosmos = Menu(7);
        var home = cosmos.Home;
        var belts = home.Belts.OrderBy(b => b.InnerKm).ToList();
        Assert.Equal(["asteroid", "ice"], belts.Select(b => b.Kind));
        double snow = cosmos.Rules.Planets.SnowLineAu * CosmosMath.AuKm;
        var ringed = home.Bodies.Where(b => b.Rings is { Opacity: > 0.5 }).ToList();
        Assert.Contains(ringed, b => b.Kind == BodyKind.GasGiant && b.Orbit.SemiMajorAxisKm > snow);
        Assert.InRange(belts[0].InnerKm, cosmos.World.Orbit.SemiMajorAxisKm, snow);
        Assert.True(belts[1].InnerKm > ringed.Max(b => b.Orbit.SemiMajorAxisKm));

        var hole = cosmos.FindSystem("brasa")!;
        Assert.Equal(StarKind.BlackHole, hole.Star.Kind);
        Assert.True(hole.Star.AccretionPerYear > 0);
        Assert.InRange((hole.Star.PosLy - home.Star.PosLy).Length, 10, 60);
    }

    [Fact]
    public void Every_body_has_a_name_that_never_changes_and_other_seeds_have_others()
    {
        var cosmos = Menu(7);
        List<string> Names(CosmosWorld c) => c.Home.Bodies.Select(b => CelestialNames.Body(c, c.Home, b)).ToList();
        var names = Names(cosmos);
        Assert.Equal(names, Names(Menu(7)));
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches(@"^(Cometa )?\p{Lu}\p{L}{2,}$", n));
        Assert.Contains("Lua", names); // o declarado vale
        Assert.True(Names(Menu(8)).Except(names).Count() > names.Count / 2);
        Assert.Equal("Sol", CelestialNames.System(cosmos, cosmos.Home.Star.Address));
        Assert.StartsWith("Coração de ", CelestialNames.System(cosmos, cosmos.FindSystem(CosmosWorld.CoreId)!.Star.Address));
    }

    /// <summary>As sílabas dão poucos milhares de nomes: sem o cuidado, uns mundos em cem teriam dois astros de casa com o mesmo.</summary>
    [Fact]
    public void No_two_bodies_of_a_home_share_a_name()
    {
        var rules = MenuWorlds.Load("vila-pequena", 7).World.CosmosRules!;
        var repeated = Enumerable.Range(1, 600).Where(seed =>
        {
            var cosmos = Of(rules, (ulong)seed);
            var names = cosmos.Home.Bodies.Select(b => CelestialNames.Body(cosmos, cosmos.Home, b)).Append("Sol").ToList();
            return names.Distinct().Count() != names.Count;
        });
        Assert.Empty(repeated);
    }

    [Fact]
    public void In_other_systems_the_planet_takes_the_name_of_the_star_and_the_moon_the_name_of_the_planet()
    {
        var cosmos = Of(new CosmosRules(), 7);
        var c = cosmos.Home.Star.Address.Sector;
        int moons = 0;
        foreach (var star in cosmos.StarsIn(new SectorCoord(c.X + 1, c.Y, c.Z)))
        {
            var system = cosmos.FindSystem(star.Address.ToString())!;
            string sun = CelestialNames.System(cosmos, star.Address);
            Assert.Equal(system.Bodies.Count, system.Bodies.Select(b => CelestialNames.Body(cosmos, system, b)).Distinct().Count());
            foreach (var body in system.Bodies.Where(b => b.Kind != BodyKind.Comet))
            {
                string name = CelestialNames.Body(cosmos, system, body);
                Assert.Matches(body.ParentId is null ? $"^{sun} [IVX]+$" : $"^{sun} [IVX]+ [a-z]$", name);
                moons += body.ParentId is null ? 0 : 1;
            }
        }
        Assert.True(moons > 0);
    }

    [Fact]
    public void The_sun_at_ten_parsecs_has_its_absolute_magnitude() => Assert.Equal(4.83, CelestialNames.ApparentMagnitude(1, 32.6156), 9);
}
