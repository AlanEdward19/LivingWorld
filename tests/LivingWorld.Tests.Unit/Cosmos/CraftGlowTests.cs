using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Cosmos;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#1181: de quem vem a caminho, este mundo só vê a luz do motor que freia.</summary>
public sealed class CraftGlowTests(ITestOutputHelper output)
{
    private const long Hour = 3_600_000;
    private static readonly GlowRules Lit = new() { DryKg = 5000, Share = 0.05 };

    private static Castaway First(CraftRules craft)
    {
        var rules = new CosmosRules { Events = new() { Ends = new() { PerCentury = 30 }, Exodus = new() { PerEnd = 1, Craft = craft } } };
        return Of(rules).Events.Castaways(0, 36525L * Day)[0];
    }

    /// <summary>Confere com a conta feita à parte: potência do jato ÷ esfera, e a hora em que ela passa do limite do olho.</summary>
    [Fact]
    public void The_light_is_the_power_of_the_engine_over_the_distance()
    {
        var who = First(PassageTests.Calm);
        var glow = who.Passage!.Glow(Lit, who.EndMs - 10 * Hour)!;
        double left = 0.5 * 9.80665 * who.Voyage.AccelerationG * 36000.0 * 36000, meters = glow.LeftLy * 9.4607304725808e15; // freia de lá até aqui em 10 h
        Assert.InRange(meters / left, 0.98, 1.02);
        double mass = 2 * 5000, power = mass * 9.80665 * who.Voyage.AccelerationG * 299_792_458 * 0.05;
        double magnitude = -2.5 * Math.Log10(power / (4 * Math.PI * meters * meters) / 2.518021002e-8);
        Assert.InRange(glow.Magnitude, magnitude - 0.1, magnitude + 0.1); // com o tanque em dobro, chega ainda com o próprio peso em combustível
        long seen = who.Passage.SeenFromMs(Lit, 6)!.Value;
        output.WriteLine($"visível a olho nu {(who.EndMs - seen) / (double)Hour:0.0} h antes");
        Assert.InRange((who.EndMs - seen) / (double)Hour, 15, 30);
        Assert.True(who.Passage.Glow(Lit, seen)!.Magnitude <= 6);
        Assert.False(who.Passage.Glow(Lit, seen - Hour)?.Magnitude <= 6);
    }

    [Fact]
    public void The_light_takes_time_to_arrive()
    {
        var who = First(PassageTests.Calm);
        long now = who.EndMs - 60 * Day;
        var glow = who.Passage!.Glow(Lit, now)!;
        Assert.InRange((now - glow.SentMs) / Voyage.YearMs, glow.LeftLy - 1e-6, glow.LeftLy + 1e-6);
        Assert.True(glow.LeftLy > who.Passage.At(now).LeftLy); // ela já está mais perto do que parece
        Assert.Null(who.Passage.Glow(Lit, who.Voyage.DepartMs + Day));  // a luz da partida ainda não chegou
    }

    [Fact]
    public void A_stopped_engine_is_dark_and_a_craft_that_does_not_arrive_is_never_announced()
    {
        var lost = Of(new CosmosRules { Events = new() { Ends = new() { PerCentury = 30 }, Exodus = new() { PerEnd = 1, Craft = PassageTests.Calm with { FuelMargin = new(0.4, 0.4) } } } });
        long ms = 100 * Day;
        var adrift = lost.Events.Underway(ms).First(c => c.Passage!.End == PassageEnd.Adrift);
        Assert.Null(adrift.Passage!.SeenFromMs(Lit, 30));
        long dry = adrift.Passage.Moments.First(m => m.Kind == PassageMomentKind.FuelOut).AtMs;
        Assert.Null(adrift.Passage.Glow(Lit, dry + 400 * 365 * Day));
    }

    /// <summary>A olho nu só um ponto de luz na última noite; com observatório, dias antes e com medida. Sem o bloco, nada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_eye_sees_a_light_on_the_last_night_and_an_observatory_measures_it_before()
    {
        CraftRules With(params SkyAid[] aids) => PassageTests.Calm with { Glow = Lit with { Aids = aids } };
        var (dark, plain) = VoyageOrderTests.Midway(PassageTests.Calm, 0.2);
        Assert.Empty(CraftSights.Of(dark.World));
        int place = dark.World.Workplaces.First(w => w.Employees.Count > 0 && !w.Closed).LocationType.Id;

        var (eye, _) = VoyageOrderTests.Midway(With(), 0.2);
        Assert.Empty(CraftSights.Of(eye.World));
        eye.Until(plain.Voyage.ArriveMs - 3 * Hour);
        var light = Assert.Single(CraftSights.Of(eye.World));
        Assert.False(light.Measured);
        Assert.InRange(light.SinceMs!.Value, plain.Voyage.ArriveMs - 2 * Day, eye.Now);
        Assert.DoesNotContain(plain.Id, light.Id, StringComparison.Ordinal);
        Assert.Equal(light.SinceMs, eye.World.Cosmos!.Events.Window(eye.Now, eye.Now + Day, k => k == CosmosEventKind.Arrival).Single().Data.WarningMs);

        double half = 1 - 2.0 / ((plain.Voyage.ArriveMs - plain.Voyage.DepartMs) / (double)Day);
        var (watched, _) = VoyageOrderTests.Midway(With(new SkyAid { LocationType = place, Magnitude = 14 }), half);
        var measured = Assert.Single(CraftSights.Of(watched.World));
        Assert.True(measured.Measured);
        Assert.Null(measured.SinceMs); // o olho ainda não a vê
        Assert.Equal(VoyageOrders.Underway(watched.World)[0].EndMs, measured.ArriveMs);
        Assert.True(VoyageOrders.Give(watched.World, new LivingWorld.Simulation.Scheduling.TickContext(watched.World, watched.World.Rng, watched.World.Scheduler), new VoyageOrder(watched.Id, 0, 0, VoyageOrderKind.Prevent)).IsSuccess);
        watched.Hours(3);
        Assert.Empty(CraftSights.Of(watched.World)); // o motor parou: a luz some
    }

    [Fact]
    public void Bad_data_is_refused_by_the_name_of_the_field()
    {
        string? Error(GlowRules glow) => CosmosValidation.Validate(new CosmosRules { Events = new() { Exodus = new() { Craft = new() { Glow = glow } } } });
        Assert.Null(Error(new()));
        Assert.Contains("Glow.Share", Error(new() { Share = 2 }), StringComparison.Ordinal);
        Assert.Contains("Glow.BeamDeg", Error(new() { BeamDeg = 0 }), StringComparison.Ordinal);
        Assert.Contains("Glow.Aids[0].LocationType", Error(new() { Aids = [new()] }), StringComparison.Ordinal);
    }

    /// <summary>A queda de outra coisa se sabe antes; a chegada de quem vem de fora, só no instante dela.</summary>
    [Fact]
    public void An_arrival_is_known_only_once_it_has_fallen()
    {
        CosmosEvent At(string id, CosmosEventKind kind, long ms) => new(id, kind, "home", ms, ms, null, null, 0, new CosmosEventData());
        CosmosEvent[] sky = [At("came", CosmosEventKind.Arrival, 90), At("now", CosmosEventKind.Arrival, 100), At("coming", CosmosEventKind.Arrival, 101), At("rock", CosmosEventKind.Impact, 500)];
        Assert.Equal(["came", "now", "rock"], Landings.Known(sky, 100).Select(e => e.Id));
    }
}
