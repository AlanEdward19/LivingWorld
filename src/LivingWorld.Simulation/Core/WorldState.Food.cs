using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a comida que estraga na despensa das casas (#322).
public sealed partial class WorldState
{
    /// <summary>A validade da comida das casas. Nulo no mundo sem o bloco <c>Spoilage</c>: omitido do snapshot e do hash (o mundo de antes fica idêntico).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FoodLedger? Food { get; private set; }

    /// <summary>O livro da comida, criado na primeira vez (só dentro do tick).</summary>
    internal FoodLedger FoodLedger() => Food ??= new FoodLedger();

    /// <summary>O livro mudou: o hash recalcula.</summary>
    internal void FoodChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Food));

    /// <summary>Restaura do snapshot; sem casa nenhuma, volta a nulo.</summary>
    internal void RestoreFood(FoodLedger? ledger)
    {
        Food = ledger is { Houses.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Food));
    }
}
