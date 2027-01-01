using System.Text.Json.Serialization;
using LivingWorld.Domain.Railways;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Railways;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — linhas de trem (#1505).
public sealed partial class WorldState
{
    /// <summary>As linhas de trem do cenário (bloco <c>Railways</c>). Nulo = o mundo não as tem: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RailRules? RailRules { get; private set; }

    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RailLedger? Railways { get; private set; }

    public void UseRailways(RailRules? rules, RailLedger? ledger = null)
    {
        RailRules = rules is { Enabled: true, Lines.Count: > 0 } ? rules : null;
        SetRailways(RailRules is null ? null : ledger ?? new RailLedger());
        CanonicalHashCache.MarkPropertyDirty(nameof(RailRules));
    }

    internal void SetRailways(RailLedger? ledger)
    {
        Railways = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Railways));
    }
}
