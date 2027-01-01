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

    /// <summary>#1461: os que já saíram do chão e ainda não descansam: a caminho ou velados, na ordem em que foram levados. Nulo sem nenhum: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Burial>? Burials { get; private set; }

    internal void SetBurials(IReadOnlyList<Burial>? burials)
    {
        Burials = burials is { Count: > 0 } ? burials : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Burials));
    }

    /// <summary>#1461: os túmulos e os restos, do mais antigo ao mais novo. À parte dos que estão a caminho: cada passo de quem carrega não regrava os que já descansam.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Burial>? Graves { get; private set; }

    internal void SetGraves(IReadOnlyList<Burial>? graves)
    {
        Graves = graves is { Count: > 0 } ? graves : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Graves));
    }
}
