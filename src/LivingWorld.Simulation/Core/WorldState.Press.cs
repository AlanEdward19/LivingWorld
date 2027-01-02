using System.Text.Json.Serialization;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Press;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a imprensa (#1566).
public sealed partial class WorldState
{
    /// <summary>Os jornais do cenário (bloco <c>Press</c>). Nulo = o mundo não tem imprensa: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PressRules? PressRules { get; private set; }

    /// <summary>As pistas, as histórias e as edições. Nulo com o bloco desligado.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PressLedger? Press { get; private set; }

    public void UsePress(PressRules? rules, PressLedger? ledger = null)
    {
        PressRules = rules is { Enabled: true, Outlets.Count: > 0 } ? rules : null;
        Press = PressRules is null ? null : ledger ?? new PressLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(PressRules));
        PressChanged();
    }

    internal void PressChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Press));
}
