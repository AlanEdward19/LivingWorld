using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Favors;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — os pedidos entre moradores (#1444).
public sealed partial class WorldState
{
    /// <summary>Os pedidos de pé e os recentes. Nulo enquanto ninguém pediu nada: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FavorLedger? Favors { get; private set; }

    /// <summary>O livro, criado no primeiro pedido; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal FavorLedger FavorBook()
    {
        Favors ??= new FavorLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(Favors));
        return Favors;
    }

    internal void RestoreFavors(FavorLedger? ledger)
    {
        Favors = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Favors));
    }
}
