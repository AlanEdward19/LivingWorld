using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Study;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState: o estudo de poderes (#1371).
public sealed partial class WorldState
{
    /// <summary>Nulo enquanto o cenário não declara <c>Extraordinary.Study</c>: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StudyLedger? PowerStudy { get; private set; }

    internal void SetPowerStudy(StudyLedger? ledger)
    {
        PowerStudy = ledger;
        TouchPowerStudy();
    }

    /// <summary>Quem mexe no livro avisa: o hash guardado dele não vale mais.</summary>
    internal void TouchPowerStudy() => CanonicalHashCache.MarkPropertyDirty(nameof(PowerStudy));
}
