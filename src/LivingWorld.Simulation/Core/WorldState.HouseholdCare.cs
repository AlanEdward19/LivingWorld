using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — quem na casa precisa de cuidado e quem cuida (#151). As regras moram em FamilyRules.Care.
public sealed partial class WorldState
{
    private CareLedger? _householdCare;

    /// <summary>Gestantes, paridas e velhos que largaram o trabalho pesado. Nulo enquanto não há ninguém: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CareLedger? HouseholdCare => _householdCare is { IsEmpty: false } ? _householdCare : null;

    /// <summary>O livro para escrever (criado na primeira vez).</summary>
    internal CareLedger HouseholdCareBook => _householdCare ??= new CareLedger();

    public void RestoreHouseholdCare(CareLedger? ledger)
    {
        _householdCare = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(HouseholdCare));
    }
}
