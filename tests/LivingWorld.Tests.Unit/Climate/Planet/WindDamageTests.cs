using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Climate.Planet;

/// <summary>#317: o vento forte fere os prédios, pelo dano e pelo conserto que já existem (ADR-0073).</summary>
public sealed class WindDamageTests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>A vila do menu com o limiar baixo, para o vento comum dela já contar como vendaval; <paramref name="damage"/> nulo = desligado.</summary>
    private static (WorldState World, WorldClock Clock, Log Log) Village(string? damage)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["Seed"] = 2;
        root["Climate"]!["Weather"]!["Planet"]!["Atmosphere"]!["Storms"] = new JsonObject { ["WindDamage"] = damage is null ? null : JsonNode.Parse(damage) };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var log = new Log();
        return (loaded.Value.World, new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, log), log);
    }

    /// <summary>Emanuel (2011): nada até 25,7 m/s, metade a 74,7, e o cubo do que passa do limiar entre um e outro.</summary>
    [Theory]
    [InlineData(10, 0)]
    [InlineData(25.7, 0)]
    [InlineData(33, 0.0033)]
    [InlineData(50, 0.109)]
    [InlineData(74.7, 0.5)]
    [InlineData(90, 0.6932)]
    public void The_share_destroyed_follows_the_published_curve(double windMs, double share) =>
        Assert.Equal(share, new WindDamageRules().Fraction(windMs), 0.0006);

    [Fact]
    public void A_storm_of_many_days_counts_by_its_strongest_day()
    {
        var rules = new WindDamageRules();
        int[] winds = [100, 400, 600, 500, 600, 200];
        int total = 0;
        for (int i = 1; i < winds.Length; i++) total += WindDamage.AddedPm(rules, winds[i - 1], winds[i]);
        int peak = (int)Math.Round(1000 * rules.Fraction(60));
        int second = peak - (int)Math.Round(1000 * rules.Fraction(50)); // amainou e voltou: só o que cresceu de novo
        Assert.Equal(peak + second, total);
    }

    [Fact]
    public void Strong_wind_hurts_the_houses_and_their_owners_repair_them()
    {
        var (world, clock, log) = Village("""{ "ThresholdMs": 8, "HalfMs": 30 }""");
        clock.Run(world, 120 * world.Calendar.HoursPerDay);

        var storms = log.Events.Where(e => e.Kind == WorldEventKind.WindStorm).ToList();
        var hurt = log.Events.Where(e => e.Kind == WorldEventKind.StructureDamaged).ToList();
        Assert.NotEmpty(storms);
        Assert.NotEmpty(hurt);
        Assert.All(hurt, e => Assert.Contains(storms, s => s.EventId == e.CauseEventId));
        Assert.All(hurt, e => Assert.Equal("0", e.Payload.Split('|')[3])); // ninguém fez
        // a obra de sempre repõe: aberta depois da tempestade, e algum prédio ferido já está com menos dano do que levou
        var worst = hurt.GroupBy(e => e.Payload.Split('|')[0]).ToDictionary(g => long.Parse(g.Key, System.Globalization.CultureInfo.InvariantCulture),
            g => g.Max(e => int.Parse(e.Payload.Split('|')[2], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains(world.Buildings, x => worst.TryGetValue(x.Id.Value, out int pm) && x.DamagePm < pm);
    }

    /// <summary>Sem mexer na regra: na semente 47 com o tempo pedido a 25° N, um furacão de ~38 m/s passa no ano 10 e fere todas as casas em 1 a 2%. Os
    /// donos consertam, também o idoso que mora só (a obra dele abria e era desfeita todo dia). Medido: 12 de 18 em
    /// 16 dias e 6 ainda feridos no fim do ano 11; esses esperam madeira ou mão, defeito da obra em geral (#899: resolvido, o teto desce).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_hurricane_of_the_place_hurts_the_village_and_it_rebuilds()
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["Seed"] = 47;
        root["Climate"]!["Weather"]!["LatitudeDeg"] = 25;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, log) = (loaded.Value.World, new Log());
        new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, log).Run(world, 11 * world.Calendar.HoursPerYear);
        Assert.Single(log.Events, e => e.Kind == WorldEventKind.WindStorm);
        var hurt = log.Events.Where(e => e.Kind == WorldEventKind.StructureDamaged).ToList();
        Assert.True(hurt.Count >= 10, $"{hurt.Count} prédios");
        Assert.All(hurt, e => Assert.InRange(int.Parse(e.Payload.Split('|')[2], System.Globalization.CultureInfo.InvariantCulture), 1, 50));
        int still = world.Buildings.Count(b => b.DamagePm > 0);
        Assert.True(still <= hurt.Count / 3, $"{still} de {hurt.Count} ainda feridos");
        // a obra só fica sem dono quando quem morava ali partiu ou morreu desde a véspera (#164: a moça de 18 anos que morava só emigrou), nunca com o idoso ainda em casa
        Assert.All(log.Events.Where(e => e.Kind == WorldEventKind.WorkAbandoned && e.Payload.Contains("|reparo|", StringComparison.Ordinal) && e.Payload.Contains("|sem-dono|", StringComparison.Ordinal)),
            e => Assert.Contains(log.Events, was => was.Kind is WorldEventKind.Emigrated or WorldEventKind.Death && was.Tick <= e.Tick && was.Tick >= e.Tick - world.Calendar.HoursPerDay));
    }

    /// <summary>O mundo com planeta salvo antes da #317 não tem o campo: grava igual, abre nas duas formas com o mesmo hash e segue sem o dano.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_the_same_hash()
    {
        var (world, clock, _) = Village(null);
        clock.Run(world, 3 * world.Calendar.HoursPerDay);
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);
        Assert.Contains("TropicalMinSeaC", json);
        Assert.DoesNotContain("WindDamage", json);
        Assert.DoesNotContain("\"Gale\"", json);
        foreach (var opened in new[] { WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Null(WindDamage.RulesOf(opened));
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(opened));
        }
    }

    [Fact]
    public void Without_the_rule_the_same_wind_hurts_nothing()
    {
        var (world, clock, log) = Village(null);
        clock.Run(world, 120 * world.Calendar.HoursPerDay);
        Assert.Null(WindDamage.RulesOf(world));
        Assert.All(world.Buildings, b => Assert.Equal(0, b.DamagePm));
        Assert.DoesNotContain(log.Events, e => e.Kind is WorldEventKind.WindStorm or WorldEventKind.StructureDamaged);
    }

    [Theory]
    [InlineData(2, 74.7, "WindDamage.ThresholdMs")]
    [InlineData(30, 30, "WindDamage.HalfMs")]
    public void A_bad_rule_fails_naming_the_field(double threshold, double half, string field) =>
        Assert.StartsWith(field, StormRules.Validate(new StormRules { WindDamage = new() { ThresholdMs = threshold, HalfMs = half } }));
}
