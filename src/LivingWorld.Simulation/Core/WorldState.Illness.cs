using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as doenças do sandbox (#321).
public sealed partial class WorldState
{
    /// <summary>As doenças do sandbox (casos, imunidades, idas). Nulo no mundo sem o bloco <c>Illness</c> ou enquanto ninguém adoeceu: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IllnessLedger? Illness { get; private set; }

    /// <summary>O livro, criado na primeira vez (só dentro do tick).</summary>
    internal IllnessLedger IllnessLedger() => Illness ??= new IllnessLedger();

    /// <summary>O livro mudou: o hash recalcula.</summary>
    internal void IllnessChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Illness));

    /// <summary>Restaura do snapshot; vazio volta a nulo.</summary>
    internal void RestoreIllness(IllnessLedger? ledger)
    {
        Illness = ledger is { IsEmpty: false } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Illness));
    }
}
