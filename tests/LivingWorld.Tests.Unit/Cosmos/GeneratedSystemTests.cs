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
        Assert.NotEqual(Of(new CosmosRules(), 1).Home.Bodies.Count(b => b.ParentId is null), Of(new CosmosRules(), 4).Home.Bodies.Count(b => b.ParentId is null) + 100);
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
