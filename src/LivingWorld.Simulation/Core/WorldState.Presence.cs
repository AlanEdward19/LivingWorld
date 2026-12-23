using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Population.Presence;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — presença nas interações (#68): as regras do cenário e os encontros que faltam acontecer.
public sealed partial class WorldState
{
    private EncounterLedger? _encounters;

    /// <summary>Que mecânicas exigem encontro. Nulo = nenhuma (o mundo de antes, com o mesmo hash).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PresenceRules? PresenceRules { get; private set; }

    /// <summary>Encontros pendentes. Nulo enquanto nunca se marcou nenhum.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EncounterLedger? Encounters => _encounters is { IsEmpty: false } ? _encounters : null;

    internal EncounterLedger EncounterBook => _encounters ??= new EncounterLedger();

    /// <summary>Liga (ou desliga, com nulo) a presença neste mundo; <paramref name="ledger"/> vem do snapshot.</summary>
    public void UsePresence(PresenceRules? rules, EncounterLedger? ledger = null)
    {
        PresenceRules = rules is { Any: true } ? rules : null; // nenhuma mecânica = o mundo de antes, no hash inclusive
        _encounters = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(PresenceRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Encounters));
    }
}
