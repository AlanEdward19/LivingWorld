using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o gelo e a queimadura que um poder deixou no chão (#1369).
public sealed partial class WorldState
{
    /// <summary>Nulo enquanto não há nenhuma: omitido do snapshot e do hash, e nada roda.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ElementMark>? GroundMarks { get; private set; }

    internal void SetGroundMarks(IReadOnlyList<ElementMark>? marks)
    {
        GroundMarks = marks is { Count: > 0 } ? marks : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(GroundMarks));
    }
}
