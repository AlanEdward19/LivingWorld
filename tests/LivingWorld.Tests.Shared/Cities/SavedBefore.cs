using System.Reflection;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>Épica #687: o mundo gravado antes de um campo existir tem de reabrir com o mesmo hash. Tira do retrato os campos novos (como estava
/// gravado antes), reabre e compara o JSON canônico inteiro (o que entra no hash; os contadores voláteis não voltam de um mundo gravado).</summary>
public static class SavedBefore
{
    /// <param name="fields">Nomes dos campos novos; saem de qualquer nível do retrato.</param>
    /// <returns>Quantos campos saíram, se o retrato reaberto é igual ao gravado, e o mundo reaberto.</returns>
    public static (int Removed, bool Same, WorldState Reopened) Reopen(WorldState world, params string[] fields)
    {
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        int removed = Strip(saved, fields.ToHashSet(StringComparer.Ordinal));
        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());
        return (removed, JsonNode.DeepEquals(Canonical(saved), Canonical(JsonNode.Parse(WorldSnapshot.Serialize(reopened))!)), reopened);
    }

    private static JsonNode Canonical(JsonNode snapshot)
    {
        foreach (var property in typeof(WorldState).GetProperties())
            if (property.GetCustomAttribute<CanonicalAttribute>() is null) snapshot.AsObject().Remove(property.Name);
        return snapshot;
    }

    private static int Strip(JsonNode? node, HashSet<string> fields)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            foreach (var field in fields) if (o.Remove(field)) removed++;
            foreach (var (_, child) in o) removed += Strip(child, fields);
        }
        else if (node is JsonArray a)
            foreach (var child in a) removed += Strip(child, fields);
        return removed;
    }
}
