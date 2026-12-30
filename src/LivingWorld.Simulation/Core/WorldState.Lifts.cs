using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — quem pediu para levar nos braços um corpo que alguém joga (#1361).
public sealed partial class WorldState
{
    /// <summary>Os pedidos à espera de resposta. Nulo enquanto não há nenhum: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LiftLedger? Lifts { get; private set; }

    /// <summary>Troca a lista inteira; vazia volta a nulo.</summary>
    internal void SetLifts(IEnumerable<LiftAsk> asks) => RestoreLifts(new LiftLedger { Asks = [.. asks] });

    internal void RestoreLifts(LiftLedger? ledger)
    {
        Lifts = ledger is { Asks.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Lifts));
    }
}
