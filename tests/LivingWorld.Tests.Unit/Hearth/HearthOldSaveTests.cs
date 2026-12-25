using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>Regra do épico #687: o mundo gravado antes da #189 (sem os campos dela no JSON) reabre com o mesmo hash canônico.</summary>
public sealed class HearthOldSaveTests
{
    private static readonly string[] New = ["HearthRules", "Hearth"];

    [Fact]
    public void A_world_saved_before_the_rule_reopens_with_the_same_hash()
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 60);
        clock.Run(world, 45 * world.Calendar.HoursPerDay);
        var old = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(old) > 0); // o mundo de hoje tem os campos

        var reopened = WorldSnapshot.Deserialize(old.ToJsonString());

        Assert.Equal("", string.Join("; ", Differences(Canonical(old), Canonical(JsonNode.Parse(WorldSnapshot.Serialize(reopened))!), "$").Take(5)));
        Assert.Equal(WorldSnapshot.CanonicalHash(reopened), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(reopened))));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 3 * reopened.Calendar.HoursPerDay); // e anda
        Assert.Equal(0, Strip(JsonNode.Parse(WorldSnapshot.Serialize(reopened))));
    }

    /// <summary>Só o que entra no hash canônico: os contadores voláteis não voltam do disco, por projeto.</summary>
    private static JsonObject Canonical(JsonNode saved)
    {
        var o = saved.DeepClone().AsObject();
        foreach (var p in WorldSnapshot.ReflectedProperties)
            if (p.GetCustomAttribute<CanonicalAttribute>() is null) o.Remove(p.Name);
        return o;
    }

    private static IEnumerable<string> Differences(JsonNode? a, JsonNode? b, string path)
    {
        if (JsonNode.DeepEquals(a, b)) return [];
        if (a is JsonObject x && b is JsonObject y)
            return x.Select(p => p.Key).Union(y.Select(p => p.Key)).SelectMany(k => Differences(x[k], y[k], $"{path}.{k}"));
        if (a is JsonArray m && b is JsonArray n && m.Count == n.Count)
            return Enumerable.Range(0, m.Count).SelectMany(i => Differences(m[i], n[i], $"{path}[{i}]"));
        return [$"{path}: {a?.ToJsonString() ?? "ausente"} -> {b?.ToJsonString() ?? "ausente"}"];
    }

    private static int Strip(JsonNode? node)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            foreach (string key in New) if (o.Remove(key)) removed++;
            foreach (var (_, child) in o.ToList()) removed += Strip(child);
        }
        else if (node is JsonArray a)
            foreach (var child in a) removed += Strip(child);
        return removed;
    }

    /// <summary>O log guarda o tipo do evento pelo número: tipo novo entra no fim da lista, senão o mundo salvo lê um evento por outro.</summary>
    [Fact]
    public void The_new_event_kinds_do_not_renumber_the_recorded_ones()
    {
        Assert.Equal(139, (int)LivingWorld.Domain.History.WorldEventKind.WindStorm);
        Assert.True(LivingWorld.Domain.History.WorldEventKind.HouseWentCold > LivingWorld.Domain.History.WorldEventKind.GaleInjury);
    }

    /// <summary>A linha da casa e a da roupa são gravadas só pelos valores: cada campo volta para o lugar, a linha curta (gravada antes de um
    /// campo existir, ou com o fim no padrão) abre com o padrão, e a comprida demais é recusada em vez de lida torta.</summary>
    [Fact]
    public void House_and_garment_rows_come_back_field_by_field()
    {
        var full = new HouseHearth
        {
            Household = 1000,
            EmberMilli = 2,
            LampMilli = 3,
            NeedMilli = 4,
            BurnedMilli = 5,
            ChillCenti = 6,
            MonthChillCenti = 7,
            MonthDays = 8,
            LastChillCenti = 9,
            LampOn = true,
            SewnCentiHours = 11,
            Gatherer = 12,
            GatherDay = 13,
        };
        var ledger = new HearthLedger
        {
            Day = 40,
            Houses = [full, new HouseHearth { Household = 1002, EmberMilli = 7 }, new HouseHearth { Household = 1007, GatherDay = 0 }],
            Garments = [new WinterGarment { Npc = 5000, Material = 2, Condition = 5 }, new WinterGarment { Npc = 5003, Material = 7 }],
        };
        string json = JsonSerializer.Serialize(ledger);
        var read = JsonSerializer.Deserialize<HearthLedger>(json)!;

        for (int i = 0; i < 3; i++) Same(ledger.Houses[i], read.Houses[i]);
        for (int i = 0; i < 2; i++) Same(ledger.Garments[i], read.Garments[i]);
        Assert.Contains("\"Garments\":[[5000,2,5],[3,7]]", json); // a distância até a linha de cima; o padrão no fim não vai
        Assert.Contains(",[2,7],", json);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<HearthLedger>("{\"Garments\":[[1,2,3,4]]}"));

        static void Same<T>(T wrote, T got)
        {
            foreach (var field in typeof(T).GetProperties()) Assert.Equal((field.Name, field.GetValue(wrote)), (field.Name, field.GetValue(got)));
        }
    }

    /// <summary>#156: a linha de uma pessoa não cresce com a idade do mundo, em que os números têm cada vez mais dígitos.</summary>
    [Fact]
    public void A_row_weighs_the_same_in_an_old_world_as_in_a_young_one()
    {
        int Size(long first) => JsonSerializer.Serialize(new HearthLedger
        {
            Houses = [.. Enumerable.Range(0, 50).Select(i => new HouseHearth { Household = first + i * 2, NeedMilli = 900 })],
            Garments = [.. Enumerable.Range(0, 200).Select(i => new WinterGarment { Npc = first + i * 3, Material = 7, Condition = 5_000 })],
        }).Length;

        Assert.InRange(Size(1_000_000) - Size(1), 0, 20); // só o primeiro número de cada tabela
    }
}
