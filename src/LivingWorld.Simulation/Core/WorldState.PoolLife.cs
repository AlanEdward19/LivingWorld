using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a vida resumida de quem está no agregado (#212): só as regras; as casas saem de conta, não são guardadas.
public sealed partial class WorldState
{
    /// <summary>As regras do agregado com famílias e lembranças. Nulo = quem sai do agregado chega sozinho e sem passado, com o mesmo hash de antes.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PoolLifeRules? PoolLife { get; private set; }

    /// <summary>Liga (ou desliga, com nulo) a vida do agregado neste mundo.</summary>
    public void UsePoolLife(PoolLifeRules? rules)
    {
        PoolLife = rules is { Any: true } ? rules : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(PoolLife));
    }
}
