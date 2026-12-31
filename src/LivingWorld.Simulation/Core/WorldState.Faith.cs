using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a fé vivida (#305).
public sealed partial class WorldState
{
    /// <summary>A fé que a prática deslocou, por pessoa. Nulo no mundo sem o bloco <c>Faith</c> ou enquanto ninguém praticou: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FaithLedger? Faith { get; private set; }

    /// <summary>O livro, criado na primeira vez (só dentro do tick).</summary>
    internal FaithLedger FaithLedger() => Faith ??= new FaithLedger();

    /// <summary>O livro mudou: o hash recalcula.</summary>
    internal void FaithChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Faith));

    /// <summary>Quem morreu ou foi para outro universo sai do livro. Vazio, ele volta a nulo, como ao abrir o save: senão o hash gravado não seria o do mundo reaberto.</summary>
    internal void ForgetFaithOf(NpcId npc)
    {
        if (Faith?.Forget(npc.Value) != true) return;
        if (Faith.IsEmpty) Faith = null;
        FaithChanged();
    }

    /// <summary>Restaura do snapshot; vazio volta a nulo.</summary>
    internal void RestoreFaith(FaithLedger? ledger)
    {
        Faith = ledger is { IsEmpty: false } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Faith));
    }
}
