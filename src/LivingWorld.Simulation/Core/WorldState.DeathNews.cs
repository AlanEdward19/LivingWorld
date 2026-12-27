using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a morte de que a família ainda não sabe (#144).
public sealed partial class WorldState
{
    /// <summary>Quem ainda não sabe de qual morte. Nulo enquanto ninguém espera notícia: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeathNewsLedger? DeathNews { get; private set; }

    /// <summary>O livro, criado na primeira morte longe; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal DeathNewsLedger DeathNewsBook()
    {
        DeathNews ??= new DeathNewsLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(DeathNews));
        return DeathNews;
    }

    /// <summary>Volta a nulo quando todos já sabem.</summary>
    internal void TrimDeathNews()
    {
        if (DeathNews is { Entries.Count: 0 }) DeathNews = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(DeathNews));
    }

    /// <summary>Restaura do snapshot.</summary>
    internal void RestoreDeathNews(DeathNewsLedger? ledger)
    {
        DeathNews = ledger is { Entries.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(DeathNews));
    }
}
