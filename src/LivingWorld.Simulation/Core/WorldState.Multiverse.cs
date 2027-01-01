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

    public void UseMultiverse(MultiverseRules? rules) => RestoreMultiverse(rules is null ? null : new MultiverseState(rules));

    /// <summary>O estado do multiverso para ser mudado: o hash em cache o relê.</summary>
    internal MultiverseState TouchMultiverse()
    {
        CanonicalHashCache.MarkPropertyDirty(nameof(Multiverse));
        return Multiverse ?? throw new InvalidOperationException("Multiverse: este mundo não liga o bloco no cenário");
    }

    /// <summary>#1174: ninguém daqui se lembra mais de <paramref name="npc"/>. Devolve quantas lembranças se foram.</summary>
    internal int ForgetPerson(NpcId npc)
    {
        bool About(LivingWorld.Domain.Llm.NpcMemory m) => m.OwnerId != npc && (m.Subject == npc || m.Participants.Contains(npc));
        int gone = _canonicalMemories.RemoveAll(About) + _volatileMemories.RemoveAll(About);
        if (gone > 0) _typedMemories = null;
        return gone;
    }

    /// <summary>Restaura do snapshot. Numa linha derivada o sorteio passa a ter duas raízes (<see cref="BranchFortune"/>).</summary>
    internal void RestoreMultiverse(MultiverseState? state)
    {
        Multiverse = state;
        _cosmos = null; // o céu sai da seed de origem, que a linhagem acabou de dizer
        if (state?.Lineage is { } lineage) _rng = new WorldRngRegistry(lineage.OriginSeed, Seed, _rng.Snapshot());
        CanonicalHashCache.MarkPropertyDirty(nameof(Multiverse));
    }
}
