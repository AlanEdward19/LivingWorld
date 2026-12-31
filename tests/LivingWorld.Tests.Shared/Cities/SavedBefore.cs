using System.Reflection;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>Épica #687: o mundo gravado antes de um campo existir tem de reabrir com o mesmo hash. Tira do retrato os campos novos (como estava
/// gravado antes), reabre (pelo JSON e pelo bloco posicional) e compara o JSON canônico inteiro (o que entra no hash; os contadores voláteis não voltam de um mundo gravado).</summary>
public static class SavedBefore
{
    /// <param name="fields">Nomes dos campos novos; saem de qualquer nível do retrato, menos do catálogo de necessidades (#147), onde <c>Places</c> é
    /// outra coisa.</param>
    /// <returns>Quantos campos saíram, se o retrato reaberto é igual ao gravado, e o mundo reaberto.</returns>
    public static (int Removed, bool Same, WorldState Reopened) Reopen(WorldState world, params string[] fields)
    {
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        var names = fields.ToHashSet(StringComparer.Ordinal);
        int removed = Strip(saved, names);
        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());
        // o banco guarda o bloco binário posicional: o mesmo retrato antigo, por ele, tem de dar o mesmo mundo
        var tree = WorldSnapshot.BuildPersistentTree(world);
        Strip(tree, names);
        var positional = WorldSnapshot.FromNode(PositionalTreeCodec.Decode(PositionalTreeCodec.Encode(tree))!.AsObject());
        var before = Canonical(saved);
        bool same = JsonNode.DeepEquals(before, Written(reopened)) && JsonNode.DeepEquals(before, Written(positional))
            && WorldSnapshot.CanonicalHash(reopened) == WorldSnapshot.CanonicalHash(positional);
        return (removed, same, reopened);
    }

    private static JsonNode Written(WorldState world) => Canonical(JsonNode.Parse(WorldSnapshot.Serialize(world))!);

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
            foreach (var (name, child) in o) if (name != "NeedCatalog" && name != "Catalog") removed += Strip(child, fields);
        }
        else if (node is JsonArray a)
            foreach (var child in a) removed += Strip(child, fields);
        return removed;
    }
}
