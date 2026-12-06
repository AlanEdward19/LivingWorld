using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a passada da hora em que o mundo começa (#290).
public sealed partial class WorldState
{
    /// <summary>O instante (ms) em que o mundo nasceu e ainda deve a passada horária daquela hora cheia; nulo depois do primeiro tick (e em todo mundo carregado depois dele).
    /// Omitido do snapshot e do hash quando nulo: o mundo que já andou fica idêntico ao de antes.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? OpeningPassMs { get; private set; }

    /// <summary>O mundo recém-criado (ou cuja hora de começo o cenário acaba de pôr) deve a passada do instante em que está.</summary>
    internal void OweOpeningPass()
    {
        OpeningPassMs = CurrentDate.TotalMilliseconds;
        CanonicalHashCache.MarkPropertyDirty(nameof(OpeningPassMs));
    }

    internal void ClearOpeningPass()
    {
        if (OpeningPassMs is null) return;
        OpeningPassMs = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(OpeningPassMs));
    }

    /// <summary>Restaura do snapshot; ausente = o mundo já andou.</summary>
    internal void RestoreOpeningPass(long? ms)
    {
        OpeningPassMs = ms;
        CanonicalHashCache.MarkPropertyDirty(nameof(OpeningPassMs));
    }
}
