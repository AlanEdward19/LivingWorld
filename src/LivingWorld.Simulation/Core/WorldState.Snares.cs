using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o que se armou contra quem corre por poder (#1361).
public sealed partial class WorldState
{
    /// <summary>As armadilhas no chão. Nulo enquanto não há nenhuma: omitido do snapshot e do hash, e nada roda.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SnareLedger? Snares { get; private set; }

    /// <summary>Troca a lista inteira; vazia volta a nulo.</summary>
    internal void SetSnares(IEnumerable<Snare> snares) => RestoreSnares(new SnareLedger { Snares = [.. snares] });

    internal void RestoreSnares(SnareLedger? ledger)
    {
        Snares = ledger is { Snares.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Snares));
    }
}
