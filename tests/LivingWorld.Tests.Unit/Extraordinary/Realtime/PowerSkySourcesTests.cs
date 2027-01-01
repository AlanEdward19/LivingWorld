using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1012: o emissor que só age enquanto dura um evento do céu. #1250: a nuvem sem chuva. #1013: até onde o jogador enxerga através da parede.</summary>
public class PowerSkySourcesTests
{
    private const string Sky = "\"Origins\": { \"Emitters\": [{ \"Id\": \"vento\", \"Type\": \"vento\", \"Source\": \"sky:storm\", \"DosePerHour\": 5 }], "
        + "\"Exposures\": [{ \"Type\": \"vento\", \"Threshold\": 100000, \"HealthPerDose\": 0, \"DecayPerDay\": 0.001 }] }";

    private static readonly string Weak = Power("comum", extra: "\"IntrinsicVulnerabilities\": [\"vento\"]");

    private static readonly ClimateRules Weathered = ClimateRules.Default with { Weather = WeatherRules.Default };

    private static CosmosRules Stormy(double perYear) => new()
    {
        Home = new HomeSystemRules { Bodies = [] },
        Events = new CosmosEventRules
        {
            Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
            Storms = new SolarStormRules { PerYear = perYear, MinNt = 100 },
            Supernovae = new SupernovaRules { PerCentury = 0 },
            Ends = new WorldEndRules { PerCentury = 0 },
        },
    };

    private static void Hour(PowerArena a)
    {
        new PowerRealtimeSystem().Tick(a.World, new TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink));
        a.World.CurrentDate = a.World.CurrentDate.AddHours(1);
    }

    private static double Dose(PowerArena a, long id) => (a.World.PowerOrigins?.Doses.FirstOrDefault(d => d.NpcId == id)?.Milli ?? 0) / 1000.0;

    [Fact]
    public void While_the_storm_of_the_star_lasts_who_is_outdoors_takes_dose_and_weakens_and_then_it_stops()
    {
        var a = Of(3, Weak, "comum", block: Sky, cosmos: Stormy(60));
        Place(a.World, a.Hero, new CellCoord(1, 1)); // o do jogador
        Place(a.World, a.Other, new CellCoord(1, 2)); // um morador
        var home = PlayerGround.DoorOf(a.World.Buildings.First(b => b.Position is not null && b.UnderWork is null))!.Value.Door;
        var inside = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id);
        Place(a.World, inside, home);
        Assert.NotNull(PlayerGround.InsideBuilding(a.World, inside));

        bool during = false, after = false;
        for (int h = 0; h < 24 * 60 && !after; h++)
        {
            double had = Dose(a, a.Hero.Id.Value);
            Hour(a);
            bool on = a.World.PowerOrigins?.Sky is not null;
            Assert.Equal(on ? "vento" : null, a.State.Runtime?.WeakenedBy);
            Assert.Equal(on, Dose(a, a.Hero.Id.Value) > had);
            if (on && !during) Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)))); // salvo e aberto no meio do evento
            during |= on;
            after = during && !on;
        }
        Assert.True(during && after, $"{during} {after}");
        Assert.Equal(Dose(a, a.Hero.Id.Value) / a.Hero.RateGene.Value, Dose(a, a.Other.Id.Value) / a.Other.RateGene.Value, 1); // a mesma regra para os dois
        Assert.Equal(0, Dose(a, inside.Id.Value));
        var began = a.Sink.Events.First(e => e.Payload.Contains("|sky.source|vento|começou|", StringComparison.Ordinal));
        Assert.Contains(a.Sink.Events, e => e.Payload.Contains("|sky.source|vento|acabou|", StringComparison.Ordinal) && e.CauseEventId == began.EventId);
    }

    [Fact]
    public void Who_awakens_by_it_has_the_event_of_the_sky_as_the_cause()
    {
        var a = Of(3, Power("comum") + ", " + Power("dom"), "comum", block: Sky.Replace("\"Threshold\": 100000", "\"Threshold\": 1, \"Powers\": [\"dom\"]"), cosmos: Stormy(60));
        Place(a.World, a.Other, new CellCoord(1, 2));
        for (int h = 0; h < 24 * 60 && a.World.CarrierOf(a.Other.Id) is null; h++) Hour(a);
        var began = a.Sink.Events.Where(e => e.Payload.Contains("|sky.source|vento|começou|", StringComparison.Ordinal)).Select(e => (long?)e.EventId).ToHashSet();
        var woke = a.Sink.Events.Where(e => e.Kind == WorldEventKind.PowerAwakened).ToList();
        Assert.NotEmpty(woke);
        Assert.All(woke, e => Assert.Contains(e.CauseEventId, began));
    }

    [Fact]
    public void Nothing_comes_from_a_quiet_sky()
    {
        var a = Of(3, Weak, "comum", block: Sky, cosmos: Stormy(0));
        Place(a.World, a.Hero, new CellCoord(1, 1));
        for (int h = 0; h < 48; h++) Hour(a);
        Assert.Null(a.World.PowerOrigins?.Sky);
        Assert.Equal(0, Dose(a, a.Hero.Id.Value));
    }

    [Theory]
    [InlineData("sky:chuva", 0, "Emitters[0].Source")]
    [InlineData("sky:storm", 5, "Emitters[0].RadiusM")]
    public void The_error_names_the_field(string source, double radius, string field)
    {
        string block = $"\"Origins\": {{ \"Emitters\": [{{ \"Id\": \"v\", \"Type\": \"v\", \"Source\": \"{source}\"" + (radius > 0 ? $", \"RadiusM\": {radius}" : "") + " }] }";
        Assert.Contains(field, LoadError(Weak, block));
    }

    // --- #1250 ---

    [Fact]
    public void Dry_days_go_from_clear_to_overcast_the_same_every_time_and_rain_covers_all()
    {
        var a = Of(3, Weak, "comum", climate: Weathered);
        a.Clock.Run(a.World, 24); // o tempo nasce no primeiro dia
        var seen = new List<int>();
        for (int d = 0; d < 360; d++)
        {
            a.World.CurrentDate = a.World.CurrentDate.AddHours(24);
            var row = WeatherNow.RowAt(a.World, a.Hero.CurrentLocation)!;
            var (kind, pm) = (row.Kind, 0);
            row.Kind = Precipitation.Rain;
            Assert.Equal(1000, WeatherNow.CloudPm(a.World, row));
            row.Kind = Precipitation.None;
            pm = WeatherNow.CloudPm(a.World, row);
            row.Kind = kind;
            Assert.Equal(pm, kind == Precipitation.None ? WeatherNow.CloudPm(a.World, row) : pm);
            seen.Add(pm);
        }
        Assert.InRange(seen.Count(c => c == 0), 90, 260);
        Assert.InRange(seen.Count(c => c == 1000), 20, 140);
        Assert.InRange(seen.Count(c => c is > 0 and < 1000), 80, 220);
    }

    [Fact]
    public void An_overcast_day_yields_less_than_a_clear_one_and_more_than_a_storm_and_who_does_not_declare_it_feels_nothing()
    {
        const string cover = "\"Weather\": { \"Rain\": 40, \"Snow\": 30, \"Storm\": 10, \"Cloud\": 50 }";
        string Solar(string sun) => Power("sol", "\"attribute.strength:2\"", mode: "Passive", extra: $"\"Energy\": {{ \"Max\": 1000, \"Start\": 0.1, \"Regen\": [\"sun:100\"], \"Sun\": {{ {sun} }} }}");
        var a = Of(3, Solar(cover), "sol", climate: Weathered);
        var old = Of(3, Solar(cover.Replace(", \"Cloud\": 50", "")), "sol", climate: Weathered);
        foreach (var each in (PowerArena[])[a, old]) each.Clock.Run(each.World, 24); // o tempo nasce no primeiro dia
        Place(a.World, a.Hero, new CellCoord(1, 1));
        Place(old.World, old.Hero, new CellCoord(1, 1));
        double clear = -1, closed = -1;
        for (int d = 0; d < 60 && (clear < 0 || closed < 0); d++)
        {
            foreach (var each in (PowerArena[])[a, old]) each.World.CurrentDate = each.World.CurrentDate.AddHours(d == 0 ? 12 - each.World.CurrentDate.Hour + 24 : 24);
            var row = WeatherNow.RowAt(a.World, a.Hero.CurrentLocation)!;
            row.Kind = Precipitation.None;
            row.Storm = false;
            var plain = WeatherNow.RowAt(old.World, old.Hero.CurrentLocation)!;
            plain.Kind = Precipitation.None;
            plain.Storm = false;
            var sheet = PowersView.Of(a.World, a.Ctx, a.Hero).Sun!;
            Assert.Equal(100, PowersView.Of(old.World, old.Ctx, old.Hero).Sun!.Percent);
            if (WeatherNow.CloudPm(a.World, row) == 0) { clear = sheet.Percent; Assert.DoesNotContain("cloud", sheet.Why); }
            if (WeatherNow.CloudPm(a.World, row) == 1000) { closed = sheet.Percent; Assert.Contains("cloud", sheet.Why); }
        }
        var wet = WeatherNow.RowAt(a.World, a.Hero.CurrentLocation)!;
        wet.Storm = true;
        double storm = PowersView.Of(a.World, a.Ctx, a.Hero).Sun!.Percent;
        Assert.Equal((100.0, 50.0, 10.0), (clear, closed, storm));
    }

    /// <summary>Com um terço da reserva e o céu fechado, quem vive do sol espera abrir; com o céu limpo, sai.</summary>
    [Fact]
    public void Who_lives_on_the_sun_waits_for_the_sky_to_open()
    {
        const string cover = "\"Weather\": { \"Cloud\": 20 }";
        var a = Of(3, Power("sol", "\"attribute.strength:2\"", mode: "Passive", extra: $"\"Energy\": {{ \"Max\": 1000, \"Start\": 0.3, \"Regen\": [\"sun:1\"], \"Sun\": {{ {cover} }} }}"), "sol", player: false, climate: Weathered);
        a.Clock.Run(a.World, 24);
        bool went = false, waited = false;
        for (int d = 0; d < 60 && !(went && waited); d++)
        {
            a.World.CurrentDate = a.World.CurrentDate.AddHours(d == 0 ? 12 - a.World.CurrentDate.Hour + 24 : 24);
            Place(a.World, a.Hero, new CellCoord(1, 1));
            var row = WeatherNow.RowAt(a.World, a.Hero.CurrentLocation)!;
            (row.Kind, row.Storm) = (Precipitation.None, false);
            int cloud = WeatherNow.CloudPm(a.World, row);
            if (cloud == 0) { Assert.NotNull(PowerSunSeeking.Spot(a.World, a.Hero)); went = true; }
            if (cloud == 1000) { Assert.Null(PowerSunSeeking.Spot(a.World, a.Hero)); waited = true; }
        }
        Assert.True(went && waited, $"{went} {waited}");
    }

    // --- #1013 ---

    [Fact]
    public void The_sheet_says_how_far_the_body_sees_through_walls_only_while_it_does()
    {
        var a = Of(3, Power("olho", "\"perception.see-through:20\"", mode: "Passive"), "olho");
        double? Now() => PowersView.Of(a.World, a.Ctx, a.Hero).SeesThroughM;
        Assert.Equal(20, Now());
        var had = a.State;
        a.World.UpsertExtraordinaryCarrier(had with { Runtime = new() { WeakenedBy = "pedra" } });
        Assert.Null(Now());
        a.World.UpsertExtraordinaryCarrier(had);
        a.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        Assert.Null(Now());
        var plain = Of(3, Power("comum"), "comum");
        Assert.DoesNotContain("SeesThroughM", System.Text.Json.JsonSerializer.Serialize(PowersView.Of(plain.World, plain.Ctx, plain.Hero)), StringComparison.Ordinal);
    }
}
