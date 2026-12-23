using System.Text.Json.Serialization;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a linha do tempo a que este mundo pertence (#690, ADR-0068).
public sealed partial class WorldState
{
    /// <summary>Regras, linhagem e viajantes. Nulo sem o bloco <c>Multiverse</c> no cenário: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MultiverseState? Multiverse { get; private set; }

    /// <summary>A seed do que é fixo na pessoa e no lugar (medida do prédio, propensão): a da raiz, igual em toda linha derivada.</summary>
    internal ulong OriginSeed() => Multiverse?.Lineage?.OriginSeed ?? Seed;

    internal void UseMultiverse(MultiverseRules? rules) => RestoreMultiverse(rules is null ? null : new MultiverseState(rules));

    /// <summary>Restaura do snapshot. Numa linha derivada o sorteio passa a ter duas raízes (<see cref="BranchFortune"/>).</summary>
    internal void RestoreMultiverse(MultiverseState? state)
    {
        Multiverse = state;
        if (state?.Lineage is { } lineage) _rng = new WorldRngRegistry(lineage.OriginSeed, Seed, _rng.Snapshot());
        CanonicalHashCache.MarkPropertyDirty(nameof(Multiverse));
    }
}
