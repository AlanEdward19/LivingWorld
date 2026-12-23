using System.Reflection;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Wildlife;

/// <summary>Regra do épico #687: o mundo gravado antes da #167 (sem os campos dela no JSON) reabre com o mesmo hash canônico.</summary>
public sealed class WildlifeOldSaveTests
{
    private static readonly string[] New = ["WildlifeRules", "Wildlife", "Granary", "HarvestMemory", "BornTick", "AdultGrams", "SeasonDeathPerC", "IndoorContagionPerC", "RoughSleepContagion"];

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
        Assert.True(LivingWorld.Domain.History.WorldEventKind.AnimalHunted > LivingWorld.Domain.History.WorldEventKind.GaleInjury);
    }
}
