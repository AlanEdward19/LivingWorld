using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#317: no vendaval as pessoas largam a rua, e quem fica nela pode se ferir. Para o primeiro vendaval vir logo, a vila fica
/// numa costa de furacões e o planeta tem cinco vezes as tempestades da Terra; a conta do vento, a do caminho e a do abrigo são as de sempre.</summary>
public sealed class GaleTests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private sealed record Village(WorldState World, WorldClock Clock, Log Log, long Hour, double Wind);

    /// <summary>A vila uma hora antes do primeiro vendaval que chega entre 9 h e 15 h e ainda cresce por 6 h; <paramref name="gale"/> nulo = sem a regra.</summary>
    private static Village BeforeTheGale(string? gale)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["Seed"] = 7;
        root["Climate"]!["Weather"]!["LatitudeDeg"] = 21;
        var planet = root["Climate"]!["Weather"]!["Planet"]!;
        planet["Tectonics"]!["SiteLongitudeDeg"] = 120;
        planet["Atmosphere"] = new JsonObject
        {
            ["Storms"] = new JsonObject { ["TropicalSeedsPerDay"] = 0.5, ["Gale"] = gale is null ? null : JsonNode.Parse(gale) },
        };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var (weather, site) = (PlanetClimates.Of(world)!.WeatherFor(world.Calendar), world.ClimateRules.Weather!.Site!);
        var winds = PlanetStorms.WindsFrom(weather, site, 0, (int)(3 * world.Calendar.HoursPerYear) + 7, 17.2);
        Assert.NotNull(winds);
        double Wind(long hour) => winds[hour];
        long at = world.CurrentDate.TotalHours + 48;
        while (Wind(at) < 17.2 || Wind(at - 1) >= 17.2 || Wind(at + 6) < 19 || at % 24 is < 9 or > 15) Assert.True(++at < 3 * world.Calendar.HoursPerYear, "nenhum vendaval em 3 anos");
        var log = new Log();
        var clock = new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, log);
        clock.Run(world, at - 1 - world.CurrentDate.TotalHours);
        log.Events.Clear(); // os vendavais de antes, que chegaram noutra hora
        return new Village(world, clock, log, at, Wind(at));
    }

    private static int InTheOpen(WorldState world) => world.AliveNpcIndex.Alive.Count(n => Gales.InTheOpen(world, n));

    [Fact]
    public void When_the_gale_arrives_everyone_leaves_the_street_and_goes_back_when_it_ends()
    {
        var v = BeforeTheGale("{}");
        int before = InTheOpen(v.World);
        Assert.True(before >= 10, $"{before} na rua antes");
        Assert.Equal(0, Gales.WindNow(v.World));

        v.Clock.Run(v.World, 1);
        Assert.Equal(v.Wind, Gales.WindNow(v.World));
        int during = InTheOpen(v.World);
        Assert.True(during <= before / 10, $"{during} de {before} ainda na rua");
        var began = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.GaleBegan);
        Assert.InRange(int.Parse(began.Payload.Split('|')[1], System.Globalization.CultureInfo.InvariantCulture), 10, v.World.AliveNpcIndex.Alive.Count);

        while (Gales.WindNow(v.World) > 0) { Assert.True(InTheOpen(v.World) <= before / 10); v.Clock.Run(v.World, 1); }
        int most = 0;
        for (int h = 0; h < 24; h++) { v.Clock.Run(v.World, 1); most = Math.Max(most, InTheOpen(v.World)); }
        Assert.True(most >= 10, $"no dia seguinte, no máximo {most} na rua");
    }

    /// <summary>No relógio do jogador (minuto a minuto) a corrida se vê: a rua cheia, gente a caminho, a rua vazia poucos minutos depois.</summary>
    [Fact]
    public void On_the_players_clock_people_are_seen_running_for_shelter()
    {
        var v = BeforeTheGale("{}");
        const int Minute = 60_000;
        for (int m = 0; m < 59; m++) v.Clock.Tick(v.World, Minute);
        int before = InTheOpen(v.World);
        Assert.True(before >= 10, $"{before} na rua um minuto antes");
        int walking = 0, minutes = 0;
        do
        {
            v.Clock.Tick(v.World, Minute);
            walking = Math.Max(walking, v.World.AliveNpcIndex.Alive.Count(n => n.CurrentAction == ActionType.Travel));
        }
        while (InTheOpen(v.World) > before / 10 && ++minutes < 60);
        Assert.True(walking >= before / 2, $"{walking} a caminho");
        Assert.InRange(minutes, 1, 20);
    }

    [Fact]
    public void Without_the_rule_the_same_wind_moves_nobody()
    {
        var v = BeforeTheGale(null);
        v.Clock.Run(v.World, 1);
        Assert.Equal(0, Gales.WindNow(v.World));
        Assert.True(InTheOpen(v.World) >= 10);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind is WorldEventKind.GaleBegan or WorldEventKind.GaleInjury);
    }

    /// <summary>Quem não sai da rua (aqui, por ordem de fora) se fere; quem está debaixo de teto, não. Fraco demais, morre do vendaval.</summary>
    [Fact]
    public void Whoever_stays_in_the_street_is_hurt()
    {
        var v = BeforeTheGale("""{ "HurtMs": 17.2, "HurtPerHourPerMs": 1 }""");
        var outside = v.World.AliveNpcIndex.Alive.Where(n => n.CurrentAction != ActionType.Travel && !BuildingGroundIndex.Covered(v.World, n.CurrentLocation)).Take(2).ToList();
        Assert.Equal(2, outside.Count);
        foreach (var npc in outside) npc.SetControlledAction(ActionType.Idle);
        v.Clock.Run(v.World, 1);
        Assert.DoesNotContain(v.Log.Events, e => e.Kind == WorldEventKind.GaleInjury); // a hora de correr
        outside[0].SetHealth(80);
        outside[1].SetHealth(5);
        while (Gales.WindNow(v.World) > 0) v.Clock.Run(v.World, 1);

        var hurt = v.Log.Events.Where(e => e.Kind == WorldEventKind.GaleInjury).Select(e => long.Parse(e.Payload.Split('|')[0], System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        Assert.Contains(outside[0].Id.Value, hurt);
        Assert.True(outside[0].Health < 80);
        Assert.False(outside[1].IsAlive);
        Assert.Contains(v.Log.Events, e => e.Kind == WorldEventKind.Death && e.Payload.Contains("vendaval", StringComparison.Ordinal));
        Assert.True(hurt.Count <= 5, $"{hurt.Count} feridos: quem se abrigou não se fere");
    }

    /// <summary>O vento de cada hora sai do caminho da tempestade, não do snapshot: salvo no meio do vendaval, o mundo reaberto segue igual.</summary>
    [Fact]
    public void A_world_saved_in_the_gale_goes_on_the_same()
    {
        var v = BeforeTheGale("{}");
        v.Clock.Run(v.World, 2);
        var reopened = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(v.World, out _));
        v.Clock.Run(v.World, 12);
        new WorldClock(v.Clock.Systems, v.Clock.MaxIterationsPerTick, new Log()).Run(reopened, 12);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void The_gale_lays_the_standing_grain_down()
    {
        var v = BeforeTheGale("""{ "CropLoss": 0.3 }""");
        Assert.Equal(0.3, Gales.CropLoss(v.World)); // o dia inteiro do vendaval
        while (Gales.CropLoss(v.World) > 0) v.Clock.Run(v.World, 1);
        Assert.Equal(0, v.World.CurrentDate.TotalHours % 24); // acaba com o dia
    }

    [Theory]
    [InlineData(20.8, 0)]
    [InlineData(30.8, 0.03)]
    [InlineData(500, 1)]
    public void The_risk_grows_with_the_wind(double wind, double chance) => Assert.Equal(chance, new GaleRules().HurtChance(wind), 1e-9);

    [Theory]
    [InlineData(2, 20.8, 0.2, "Gale.WindMs")]
    [InlineData(17.2, 15, 0.2, "Gale.HurtMs")]
    [InlineData(17.2, 20.8, 2, "Gale.CropLoss")]
    public void A_bad_rule_fails_naming_the_field(double wind, double hurt, double crop, string field) =>
        Assert.StartsWith(field, StormRules.Validate(new StormRules { Gale = new() { WindMs = wind, HurtMs = hurt, CropLoss = crop } }));
}
