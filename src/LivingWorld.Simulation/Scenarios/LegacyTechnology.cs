using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>A regra de conversão de mundos salvos com a tecnologia antiga (#175): a de mobilidade era um vetor sem física e sem quem soubesse, então
/// para de valer (com os protótipos dela a caminho) e o passo volta ao do corpo e do que cada um tem; a técnica de calçar fica como estava.
/// O que se inventou de verdade (<c>Invention</c>) não muda. Nada se apaga: o que saiu fica em <see cref="WorldState.LegacyCityTechnology"/>, com o
/// lugar que tinha em cada lista, e dá para refazer o mundo como estava.</summary>
internal static class LegacyTechnology
{
    private const string OldSystem = "tech-discovery";
    private const string OldMobility = "mobility";
    private const string OldRules = "EmergenceRules";

    /// <summary>O hash canônico de um mundo gravado com a regra antiga, para conferir o que se leu antes de converter; nulo num mundo de hoje.</summary>
    internal static string? SavedHashOf(JsonObject tree) =>
        tree.ContainsKey(OldRules) ? Snapshot.IncrementalHasher.ComputeSaved(tree, [OldRules]) : null;

    /// <summary>As regras antigas viram as de calçar; nulo se não dizem se estavam ligadas.</summary>
    internal static PavingRules? PavingOf(JsonObject emergence)
    {
        if (emergence["Enabled"] is not JsonValue on || !on.TryGetValue(out bool enabled)) return null;
        var d = PavingRules.Default;
        var rules = new PavingRules(enabled,
            emergence["AxisMax"] is JsonValue a && a.TryGetValue(out int axis) ? axis : d.AxisMax,
            emergence["MinSkill"] is JsonValue m && m.TryGetValue(out double skill) ? skill : d.MinSkill,
            emergence["SpreadAffinity"] is JsonValue s && s.TryGetValue(out double affinity) ? affinity : d.SpreadAffinity);
        return rules.Validate().IsSuccess ? rules : d with { Enabled = enabled };
    }

    /// <summary>Converte a árvore lida, no lugar: tira o que não vale mais, guarda no campo legado e passa o calçar para o sistema dele.</summary>
    internal static void Convert(JsonObject tree)
    {
        if (!tree.TryGetPropertyValue(OldRules, out var rules)) return;
        var kept = new JsonObject { [OldRules] = rules?.DeepClone() };
        Take(tree["Technologies"], "Technologies", static t => Text(t, "Category") == OldMobility);
        var invention = tree["Invention"] as JsonObject;
        // a bancada (#196) em que alguém montava a técnica de mobilidade da cidade
        if (Take(invention?["Prototypes"], "Prototypes", static b => Text(b, "Payload")?.StartsWith("M|", StringComparison.Ordinal) == true)) invention!.Remove("Prototypes");
        Take(tree["PendingEvents"], "PendingEvents", static e => Text(e, "SystemName") == OldSystem && !IsPaving(e));
        foreach (var e in tree["PendingEvents"] as JsonArray ?? [])
            if (Text(e, "SystemName") == OldSystem) e!["SystemName"] = PavingTechniqueSystem.SystemName;
        tree.Remove(OldRules);
        if (rules is JsonObject old && PavingOf(old) is { } paving) tree["PavingRules"] = JsonSerializer.SerializeToNode(paving, WorldSnapshot.SnapshotJsonOptions);
        tree[nameof(WorldState.LegacyCityTechnology)] = kept.ToJsonString();

        // devolve se a lista ficou vazia por isto
        bool Take(JsonNode? list, string name, Func<JsonNode?, bool> gone)
        {
            if (list is not JsonArray rows) return false;
            var taken = new JsonArray();
            for (int i = 0; i < rows.Count; i++)
                if (gone(rows[i])) taken.Add(new JsonObject { ["At"] = i, ["Row"] = rows[i]!.DeepClone() });
            if (taken.Count == 0) return false;
            for (int i = taken.Count - 1; i >= 0; i--) rows.RemoveAt(taken[i]!["At"]!.GetValue<int>());
            kept[name] = taken;
            return rows.Count == 0;
        }
    }

    private static bool IsPaving(JsonNode? e) => Text(e, "Payload")?.StartsWith(PavingTechnique.PayloadPrefix, StringComparison.Ordinal) == true;

    private static string? Text(JsonNode? row, string field) => row?[field] is JsonValue v && v.TryGetValue(out string? text) ? text : null;
}
