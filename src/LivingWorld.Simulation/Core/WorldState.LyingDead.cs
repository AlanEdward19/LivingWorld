using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — os corpos de quem morreu, enquanto ninguém os leva (#1188).
public sealed partial class WorldState
{
    /// <summary>Um por morto ainda no chão, na ordem em que caíram. Nulo sem nenhum: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LyingBody>? LyingDead { get; private set; }

    internal void SetLyingDead(IReadOnlyList<LyingBody>? bodies)
    {
        LyingDead = bodies is { Count: > 0 } ? bodies : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(LyingDead));
    }
}
