using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Cosmos;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

public sealed class GeneratedSystemTests
{
    private static readonly CosmosWorld World = Of(new CosmosRules(), seed: 7);

    private static readonly Lazy<List<PlanetarySystem>> Sample = new(() =>
    {
        var c = World.Home.Star.Address.Sector;
        return Enumerable.Range(0, 20).SelectMany(x => World.StarsIn(new SectorCoord(c.X + x, c.Y, c.Z)))
            .Select(s => World.FindSystem(s.Address.ToString())!).ToList();
    });

    [Fact]
    public void Systems_are_rebuilt_identical_and_every_body_is_found_by_its_id()
    {
        foreach (var system in Sample.Value.Take(80))
        {
            var again = World.FindSystem(system.Id)!;
            Assert.Equal(system.Bodies.Select(b => (b.Id, b.Orbit, b.MassKg)), again.Bodies.Select(b => (b.Id, b.Orbit, b.MassKg)));
            foreach (var body in system.Bodies) Assert.Equal(body.Orbit, World.FindBody(body.Id)!.Value.Body.Orbit);
        }
    }

    [Fact]
    public void Generated_orbits_are_physical()
    {
        foreach (var system in Sample.Value)
        {
            Assert.Equal(system.Bodies.Count, system.Bodies.Select(b => b.Id).Distinct().Count());
            foreach (var body in system.Bodies)
            {
                var parent = body.ParentId is null ? null : system.Find(body.ParentId);
                double center = parent?.MassKg ?? system.Star.MassKg, a = body.Orbit.SemiMajorAxisKm;
                Assert.Equal(KeplerOrbit.PeriodOf(a, center + body.MassKg) / 1e3, body.Orbit.PeriodMs / 1e3, 0.01 * body.Orbit.PeriodMs / 1e3);
                Assert.True(body.Orbit.PeriapsisKm > (parent?.RadiusKm ?? system.Star.RadiusKm) + body.RadiusKm, $"{body.Id} bate no que orbita");
                if (parent is null) continue;
                double hill = parent.Orbit.PeriapsisKm * Math.Cbrt(parent.MassKg / (3 * system.Star.MassKg));
                Assert.True(a < hill / 2, $"{body.Id} fora do alcance da gravidade do planeta");
            }
        }
    }

    [Fact]
    public void Sample_has_every_kind_of_body_rings_belts_and_air_only_where_gravity_holds_it()
    {
        var bodies = Sample.Value.SelectMany(s => s.Bodies).ToList();
        foreach (var kind in new[] { BodyKind.Rocky, BodyKind.Dwarf, BodyKind.GasGiant, BodyKind.IceGiant, BodyKind.Moon, BodyKind.Comet })
            Assert.Contains(bodies, b => b.Kind == kind);
        Assert.Contains(bodies, b => b.Rings is not null);
        Assert.Contains(Sample.Value, s => s.Belts.Count > 0);
        Assert.All(bodies.Where(b => b.Atmosphere is not null), b => Assert.Equal(5, b.Atmosphere!.Layers.Count));
        Assert.All(bodies.Where(b => b.Kind == BodyKind.Rocky && b.EscapeKmS < 2.0), b => Assert.Null(b.Atmosphere));
        Assert.Contains(bodies, b => b.Kind == BodyKind.Rocky && b.Atmosphere is not null);
        // gigante só se forma além da linha do gelo, salvo o raro quente
        var giants = Sample.Value.SelectMany(s => s.Bodies.Where(b => b.Kind == BodyKind.GasGiant).Select(b => (s, b))).ToList();
        int cold = giants.Count(g => g.b.Orbit.SemiMajorAxisKm > g.s.Rules.SnowLineAu * Math.Sqrt(g.s.Star.LuminositySolar) * CosmosMath.AuKm);
        Assert.True(cold > 0.8 * giants.Count, $"{cold} de {giants.Count}");
    }

    [Fact]
    public void An_undeclared_home_gets_neighbours_from_the_seed_that_do_not_cross_the_world()
    {
        for (ulong seed = 0; seed < 40; seed++)
        {
            var cosmos = Of(new CosmosRules(), seed);
            double a = cosmos.World.Orbit.SemiMajorAxisKm;
            Assert.Equal("home_world", cosmos.Home.Bodies[0].Id);
            Assert.All(cosmos.Home.Bodies.Where(b => b.ParentId is null && b.Kind != BodyKind.Comet && b.Id != "home_world"),
                b => Assert.True(b.Orbit.SemiMajorAxisKm / a is < 0.8 or > 1.25));
        }
        // e a vizinhança muda com a semente
        Assert.True(Enumerable.Range(0, 20).Select(s => string.Join(' ', Of(new CosmosRules(), (ulong)s).Home.Bodies.Skip(1).Select(b => b.RadiusKm))).Distinct().Count() > 15);
    }

    [Fact]
    public void Rings_moons_and_comets_obey_the_data()
    {
        var planets = new PlanetaryRules
        {
            RingChance = 1,
            MeanComets = 12,
            Detail = new()
            {
                GasRingColor = "#112233",
                IceRingColor = "#112233",
                SpinHours = new(20, 20),
                ToppledChance = 0,
                TiltDeg = new(10, 10),
                TidalLockAu = 0,
                MoonSpacing = new(3, 3),
                FirstMoonRadii = new(10, 10),
                MaxComets = 2,
                CometRadiusKm = new(4, 4),
            },
        };
        var bodies = Enumerable.Range(0, 30).SelectMany(s => Of(new CosmosRules { Planets = planets }, (ulong)s).Home.Bodies.Skip(1)).ToList();
        var rings = bodies.Where(b => b.Rings is not null).ToList();
        Assert.NotEmpty(rings);
        Assert.All(rings, b => Assert.Equal("#112233", b.Rings!.Color));
        Assert.All(bodies.Where(b => b.ParentId is null && b.Kind is not BodyKind.Comet && b.Id != "home_world"), b => Assert.Equal((10.0, 20 * 3_600_000L), (b.Spin.TiltDeg, b.Spin.RotationMs)));
        var moons = bodies.Where(b => b.ParentId is { } p && p != "home_world").ToList();
        Assert.Contains(moons, m => m.Id.EndsWith("_2", StringComparison.Ordinal));
        Assert.All(moons.Where(m => m.Id.EndsWith("_1", StringComparison.Ordinal)), m => Assert.Equal(10, m.Orbit.SemiMajorAxisKm / bodies[..bodies.IndexOf(m)].Last(b => b.Id == m.ParentId).RadiusKm, 6));
        var comets = bodies.Where(b => b.Kind == BodyKind.Comet).ToList();
        Assert.All(comets, c => Assert.Equal(4, c.RadiusKm, 9));
        Assert.InRange(comets.Count, 50, 60); // o teto de 2 por sistema
    }

    /// <summary>#697: a procura de mundos habitados pergunta sem montar o sistema; a resposta é sempre a do sistema montado, e não aloca.</summary>
    [Fact]
    public void The_quick_look_answers_as_the_built_system_without_allocating()
    {
        var rules = World.Rules with { Life = World.Rules.Life with { CivilizationChance = 0.5 } };
        var world = Of(rules, 7);
        var c = world.Home.Star.Address.Sector;
        var stars = Enumerable.Range(1, 60).SelectMany(x => world.StarsIn(new SectorCoord(c.X + x, c.Y, c.Z))).ToList();
        int lived = 0;
        foreach (var star in stars)
        {
            bool people = world.FindSystem(star.Address.ToString())!.Bodies.Any(b => b.Civilization is not null);
            Assert.Equal(people, SystemGenerator.HasPeople(rules.Planets, rules.Life, star));
            if (people) lived++;
        }
        Assert.True(lived > 5, $"{lived} de {stars.Count}");
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var star in stars) SystemGenerator.HasPeople(rules.Planets, rules.Life, star);
        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / stars.Count, 0, 50); // só um anel de gigante de vez em quando
    }

    [Theory]
    [InlineData("""{"Galaxy":{"SectorLy":0}}""", "Cosmos.Galaxy.SectorLy")]
    [InlineData("""{"Galaxy":{"Raio":3}}""", "Cosmos.Galaxy.Raio")]
    [InlineData("""{"Galaxy":{"SectorLy":"vinte"}}""", "Cosmos.Galaxy.SectorLy")]
    [InlineData("""{"Galaxy":null}""", "Cosmos.Galaxy")]
    [InlineData("""{"UniverseId":"Terra 1"}""", "Cosmos.UniverseId")]
    [InlineData("""{"Home":{"Bodies":[{"Id":"a","RadiusKm":10,"MassKg":10,"SemiMajorAxisKm":100,"Eccentricity":1.5}]}}""", "Cosmos.Home.Bodies[0].Eccentricity")]
    [InlineData("""{"Home":{"Bodies":[{"Id":"a","Parent":"b","RadiusKm":10,"MassKg":10,"SemiMajorAxisKm":100}]}}""", "Cosmos.Home.Bodies[0].Parent")]
    [InlineData("""{"Home":{"Bodies":[{"Id":"world"}]}}""", "Cosmos.Home.Bodies[0].Id")]
    [InlineData("""{"Systems":[{"Id":"home","PositionLy":[0,0,0]}]}""", "Cosmos.Systems[0].Id")]
    [InlineData("""{"Systems":[{"Id":"x","PositionLy":[0,0]}]}""", "Cosmos.Systems[0].PositionLy")]
    [InlineData("""{"Stars":{"Classes":[]}}""", "Cosmos.Stars.Classes")]
    [InlineData("""{"Planets":{"Detail":{"MoonSpacing":{"Min":3,"Max":2}}}}""", "Cosmos.Planets.Detail.MoonSpacing")]
    [InlineData("""{"Planets":{"Detail":{"SpinHours":{"Min":0,"Max":2}}}}""", "Cosmos.Planets.Detail.SpinHours.Min")]
    [InlineData("""{"Planets":{"Detail":{"GasRingColor":"bege"}}}""", "Cosmos.Planets.Detail.GasRingColor")]
    [InlineData("""{"Planets":{"Atmospheres":[{"Id":"x","Kinds":["Rocky"],"MolarMassG":20,"MinPressureKPa":1,"MaxPressureKPa":1,"Composition":[{"Gas":"N2","Share":1}],"Colors":["azul"]}]}}""", "Cosmos.Planets.Atmospheres[0].Colors[0]")]
    public void Invalid_block_is_refused_naming_the_field(string block, string field)
    {
        var result = CosmosScenarioBlock.Load("{\"Cosmos\":" + block + "}");
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error);
    }

    [Fact]
    public void Absent_or_disabled_block_is_a_world_without_cosmos()
    {
        Assert.Null(CosmosScenarioBlock.Load("{}").Value);
        Assert.Null(CosmosScenarioBlock.Load("""{"Cosmos":{"Enabled":false}}""").Value);
        Assert.NotNull(CosmosScenarioBlock.Load("""{"Cosmos":{}}""").Value);
    }
}
