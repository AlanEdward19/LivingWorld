using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as identidades secretas (#1369).
public sealed partial class WorldState
{
    /// <summary>As vidas duplas, em ordem de quem as leva. Nulo enquanto não há nenhuma: omitido do snapshot e do hash, e nada roda.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<HiddenLife>? DoubleLives { get; private set; }

    internal HiddenLife? DoubleLifeOf(long npc)
    {
        if (DoubleLives is { } all)
            for (int i = 0; i < all.Count; i++) if (all[i].Npc == npc) return all[i];
        return null;
    }

    internal void SetDoubleLife(HiddenLife life) => RestoreDoubleLives([.. (DoubleLives ?? []).Where(l => l.Npc != life.Npc).Append(life).OrderBy(l => l.Npc)]);

    internal void RestoreDoubleLives(IReadOnlyList<HiddenLife>? lives)
    {
        DoubleLives = lives is { Count: > 0 } ? lives : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(DoubleLives));
    }
}
