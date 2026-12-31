using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History.Towns;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o que a cidade vem sofrendo no ano (#827), à espera de virar um fato só.
public sealed partial class WorldState
{
    /// <summary>As séries abertas do ano, por cidade e marco. Nulo = nenhuma: fora do snapshot, com o mesmo hash de antes.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TownSeries>? TownYear { get; private set; }

    internal void SetTownYear(IReadOnlyList<TownSeries>? series)
    {
        TownYear = series is { Count: > 0 } ? series : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(TownYear));
    }
}
