using System.Text.Json.Serialization;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Wildlife;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a vida selvagem: idade e porte dos animais, caça e carne (#167).
public sealed partial class WorldState
{
    /// <summary>Corpo das espécies e caça. Nulo = a fauna de antes: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WildlifeRules? WildlifeRules { get; private set; }

    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WildLedger? Wildlife { get; private set; }

    /// <summary>Liga a vida selvagem (criação do mundo) ou restaura o estado guardado (snapshot). Regra desligada = nulo.</summary>
    public void UseWildlife(WildlifeRules? rules, WildLedger? ledger = null)
    {
        WildlifeRules = rules is { Enabled: true } ? rules : null;
        Wildlife = WildlifeRules is null ? null : ledger ?? new WildLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(WildlifeRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Wildlife));
    }
}
