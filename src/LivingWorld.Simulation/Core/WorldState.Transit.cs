using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Transit;
using LivingWorld.Simulation.Transit;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — transporte público (#1367).
public sealed partial class WorldState
{
    /// <summary>As linhas de ônibus do cenário (bloco <c>Transit</c>). Nulo = nenhuma: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TransitRules? TransitRules { get; private set; }

    /// <summary>Os trajetos, as viagens de agora e quem está nelas. Nulo sem linhas.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TransitLedger? Transit { get; private set; }

    public void UseTransit(TransitRules? rules, TransitLedger? ledger = null)
    {
        TransitRules = rules is { Enabled: true } ? rules : null;
        SetTransit(TransitRules is null ? null : ledger ?? new TransitLedger());
        CanonicalHashCache.MarkPropertyDirty(nameof(TransitRules));
    }

    internal void SetTransit(TransitLedger? ledger)
    {
        Transit = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Transit));
    }
}
