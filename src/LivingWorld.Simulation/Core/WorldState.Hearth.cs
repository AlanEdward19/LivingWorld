using System.Text.Json.Serialization;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hearth;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a casa aquecida: lenha, roupa de inverno e luz (#189).
public sealed partial class WorldState
{
    /// <summary>Lenha, roupa de inverno e luz da casa. Nulo = mundo sem elas: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HearthRules? HearthRules { get; private set; }

    /// <summary>O fogo de cada casa, a roupa de inverno de cada pessoa e a mata de cada cidade. Nulo com a regra desligada.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HearthLedger? Hearth { get; private set; }

    internal bool HearthOn => Hearth is not null;

    /// <summary>Liga a casa aquecida (criação do mundo) ou restaura o estado guardado (snapshot). Regra desligada = nulo; sem
    /// economia o cenário não a liga (<c>HearthSetup.Applies</c>).</summary>
    public void UseHearth(HearthRules? rules, HearthLedger? ledger = null)
    {
        HearthRules = rules is { Enabled: true } ? rules : null;
        Hearth = HearthRules is null ? null : ledger ?? new HearthLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(HearthRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Hearth));
    }
}
