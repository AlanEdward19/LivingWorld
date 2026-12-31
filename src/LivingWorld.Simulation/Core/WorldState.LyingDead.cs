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

    /// <summary>#1461: os que já saíram do chão: a caminho, velados ou no túmulo, na ordem em que foram levados. Nulo sem nenhum: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Burial>? Burials { get; private set; }

    internal void SetBurials(IReadOnlyList<Burial>? burials)
    {
        Burials = burials is { Count: > 0 } ? burials : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Burials));
    }
}
