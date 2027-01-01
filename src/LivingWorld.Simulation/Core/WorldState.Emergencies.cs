using System.Text.Json.Serialization;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Emergencies;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — emergências (#1369).
public sealed partial class WorldState
{
    /// <summary>As emergências do cenário (bloco <c>Emergencies</c>). Nulo = o mundo não as tem: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmergencyRules? EmergencyRules { get; private set; }

    /// <summary>As cenas que correm agora, o desgaste dos aviões e o que se contou das últimas. Nulo com o bloco desligado.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmergencyLedger? Emergencies { get; private set; }

    public void UseEmergencies(EmergencyRules? rules, EmergencyLedger? ledger = null)
    {
        EmergencyRules = rules is { Enabled: true } ? rules : null;
        SetEmergencies(EmergencyRules is null ? null : ledger ?? new EmergencyLedger());
        CanonicalHashCache.MarkPropertyDirty(nameof(EmergencyRules));
    }

    internal void SetEmergencies(EmergencyLedger? ledger)
    {
        Emergencies = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Emergencies));
    }
}
