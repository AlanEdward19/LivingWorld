using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>A regra de conversão de mundos salvos com a tecnologia antiga (#175): a de mobilidade era um vetor sem física e sem quem soubesse, então
/// é descartada (com os protótipos dela a caminho) e o passo volta ao do corpo e do que cada um tem; a técnica de calçar fica como estava.
/// O que se inventou de verdade (<c>Invention</c>) não muda.</summary>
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

    internal static List<Technology> Kept(List<Technology> technologies)
    {
        technologies.RemoveAll(static t => t.Category == OldMobility);
        return technologies;
    }

    /// <summary>A bancada (#196) em que alguém montava a técnica de mobilidade da cidade some com ela.</summary>
    internal static InventionLedger? Kept(InventionLedger? ledger)
    {
        if (ledger?.Prototypes is { } benches && benches.RemoveAll(static b => b.Payload.StartsWith("M|", StringComparison.Ordinal)) > 0 && benches.Count == 0)
            ledger.Prototypes = null;
        return ledger;
    }

    internal static List<ScheduledEvent> Kept(List<ScheduledEvent> events)
    {
        if (!events.Exists(static e => e.SystemName == OldSystem)) return events;
        var kept = new List<ScheduledEvent>(events.Count);
        foreach (var e in events)
        {
            if (e.SystemName != OldSystem) kept.Add(e);
            else if (e.Payload?.StartsWith(PavingTechnique.PayloadPrefix, StringComparison.Ordinal) == true)
                kept.Add(new ScheduledEvent(e.Id, e.TargetMs, PavingTechniqueSystem.SystemName, e.Payload));
        }
        return kept;
    }
}
