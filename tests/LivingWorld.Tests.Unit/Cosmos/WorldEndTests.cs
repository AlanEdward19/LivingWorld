using LivingWorld.Domain.Cosmos;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#688 (fase 19, gancho da #697): mundos com civilização, fins de mundo com causa física e aviso, e a viagem que chega.</summary>
public sealed class WorldEndTests
{
    private const long Year = 31_557_600_000;

    private static CosmosRules Neighbor(Func<CosmosEventRules, CosmosEventRules> events, double starMass = 1)
    {
        var rules = SolarRules();
        return rules with
        {
            Systems =
            [
                new DeclaredSystem
                {
                    Id = "neighbor", PositionLy = [26660, 20, 55], Star = new StarSpec { MassSolar = starMass, AgeGyr = 5 },
                    Bodies =
                    [
                        new BodySpec { Id = "cradle", Kind = BodyKind.Rocky, RadiusKm = 8000, MassKg = 1.2e25, SemiMajorAxisKm = 1.5e8, RotationHours = 30, Civilization = new("sp-one", 3e9, 4) },
                        new BodySpec { Id = "shard", Parent = "cradle", Kind = BodyKind.Moon, RadiusKm = 900, MassKg = 1e22, SemiMajorAxisKm = 15_000 },
                        new BodySpec { Id = "far-moon", Parent = "cradle", Kind = BodyKind.Moon, RadiusKm = 900, MassKg = 1e22, SemiMajorAxisKm = 400_000 },
                    ],
                },
            ],
            Events = events(rules.Events with { Ends = new WorldEndRules { PerCentury = 0 } }),
        };
    }

    private static string? Error(WorldEndSpec end, double starMass = 1) =>
        WorldEnds.Error(Of(Neighbor(e => e with { Ends = e.Ends with { Declared = [end with { Id = "x", AtDay = 5000 }] } }, starMass)));

    [Fact]
    public void An_end_needs_a_cause_that_physics_allows()
    {
        Assert.Null(Error(new() { Target = "neighbor", Cause = WorldEndCause.Supernova }, starMass: 15));
        Assert.StartsWith("Events.Ends.Declared[0].Cause:", Error(new() { Target = "neighbor", Cause = WorldEndCause.Supernova }));
        Assert.Null(Error(new() { Target = "neighbor_cradle", Cause = WorldEndCause.GiantImpact, ImpactorMassKg = 6e23 }));
        Assert.Contains("ImpactorMassKg", Error(new() { Target = "neighbor_cradle", Cause = WorldEndCause.GiantImpact, ImpactorMassKg = 1e15 }));
        Assert.Null(Error(new() { Target = "neighbor_shard", Cause = WorldEndCause.TidalBreakup }));
        Assert.Contains("km", Error(new() { Target = "neighbor_far-moon", Cause = WorldEndCause.TidalBreakup }));
        Assert.Contains("jovem", Error(new() { Target = "neighbor_cradle", Cause = WorldEndCause.StellarExpansion }));
        Assert.Contains("não existe", Error(new() { Target = "nowhere", Cause = WorldEndCause.Supernova }));
    }

    [Fact]
    public void A_declared_end_is_announced_before_and_says_who_lived_there()
    {
        var w = Of(Neighbor(e => e with { Ends = e.Ends with { Declared = [new() { Id = "last-day", Target = "neighbor_cradle", Cause = WorldEndCause.GiantImpact, ImpactorMassKg = 6e23, AtDay = 5000, WarningDays = 800 }] } }));
        var end = Assert.Single(w.Events.Window(5000 * Day, 5001 * Day, k => k == CosmosEventKind.WorldEnd));
        Assert.Equal(("neighbor_cradle", 5000 * Day, 4200 * Day, "giantImpact"), (end.BodyId, end.StartMs, end.Data.WarningMs!.Value, end.Data.Type));
        Assert.Equal((3e9, "sp-one"), (end.Magnitude, end.Data.Civilization!.Species));
        Assert.InRange(end.Data.DistanceLy!.Value, 5, 20);
    }

    [Fact]
    public void A_declared_supernova_shines_in_our_sky_only_when_its_light_arrives()
    {
        var w = Of(Neighbor(e => e with { Ends = e.Ends with { Declared = [new() { Id = "boom", Target = "neighbor", Cause = WorldEndCause.Supernova, AtDay = 5000 }] } }, 15));
        double years = w.Events.Window(5000 * Day, 5001 * Day, k => k == CosmosEventKind.WorldEnd).Single().Data.DistanceLy!.Value;
        var seen = w.Events.Window(0, 5000 * Day + 60 * Year, k => k == CosmosEventKind.Supernova).Single(e => e.Id == "supernova-boom");
        Assert.InRange(seen.StartMs - 5000 * Day - years * Year, -Day, Day);
        Assert.True(seen.Magnitude < -15); // a 10 anos-luz, muito mais clara que a lua cheia
    }

    [Fact]
    public void The_normal_universe_also_has_worlds_with_people_and_worlds_that_end()
    {
        var w = SolarWorld(seed: 11);
        var ends = w.Events.Window(0, 1000 * Year, k => k == CosmosEventKind.WorldEnd);
        Assert.InRange(ends.Count, 5, 40); // 2 por século, menos o que não achou ninguém perto
        Assert.All(ends, e =>
        {
            var (system, body) = w.FindBody(e.BodyId)!.Value;
            Assert.Equal(e.Data.Civilization, body.Civilization);
            Assert.True(Civilizations.Habitable(w.Rules.Life, system, body));
            Assert.InRange(e.StartMs - e.Data.WarningMs!.Value, 30 * Day, 3650 * Day);
            Assert.True(e.Data.DistanceLy < w.Rules.Events.Ends.WithinLy + 40);
        });
        Assert.All(SolarWorld().Home.Bodies, b => Assert.Null(b.Civilization)); // no Sistema Solar, só o mundo, e a gente dele o motor simula
    }

    [Fact]
    public void A_voyage_takes_relativistic_time_and_lands_at_a_place()
    {
        // 1 g até o meio e freio: 4,3 anos-luz em ~5,9 anos de casa e ~3,6 a bordo (Misner, Thorne e Wheeler, §6.2)
        var v = new Voyage("v", "a", "b", new Vec3(0, 0, 0), new Vec3(4.3, 0, 0), 0, 1, 0.999);
        Assert.InRange(v.Years, 5.8, 6.1);
        Assert.InRange(v.ShipYears, 3.4, 3.7);
        Assert.Equal(0, v.PositionLy(0).X, 9);
        Assert.Equal(2.15, v.PositionLy(v.ArriveMs / 2).X, 3);
        Assert.Equal(4.3, v.PositionLy(v.ArriveMs).X, 6);
        double last = -1;
        for (int i = 0; i <= 50; i++) { double x = v.PositionLy(v.ArriveMs / 50 * i).X; Assert.True(x > last); last = x; }

        var slow = v with { MaxVelocityC = 0.1 };
        Assert.InRange(slow.Years, 43, 43.5);
        Assert.Equal(2.15, slow.PositionLy(slow.ArriveMs / 2).X, 2);

        var w = Of(Neighbor(e => e with { Voyages = [new() { Id = "exodus", From = "neighbor_cradle", DepartDay = 100, Lat = -10, Lon = 20 }, new() { Id = "stray", From = "neighbor_cradle", DepartDay = 100 }] }));
        Assert.Null(WorldEnds.Error(w));
        var arrivals = w.Events.Window(0, 50 * Year, k => k == CosmosEventKind.Arrival);
        Assert.Equal(2, arrivals.Count);
        var planned = arrivals.Single(a => a.Id == "arrival-exodus");
        Assert.Equal((w.WorldBodyId, -10, 20, 100 * Day), (planned.BodyId, planned.Lat!.Value, planned.Lon!.Value, planned.Data.DepartMs!.Value));
        Assert.InRange(planned.StartMs, 100 * Day + 10 * Year, 100 * Day + 14 * Year);
        Assert.Equal(4, planned.Data.Civilization!.Stage);
        Assert.InRange(arrivals.Single(a => a.Id == "arrival-stray").Lat!.Value, -90, 90);
    }
}
