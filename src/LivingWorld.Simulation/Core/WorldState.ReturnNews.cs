using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a notícia da volta de quem estava sumido (#63, AD-366).
public sealed partial class WorldState
{
    /// <summary>Quem ainda não sabe de quem voltou. Nulo enquanto nenhuma notícia corre: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReturnNewsLedger? ReturnNews { get; private set; }

    /// <summary>O livro, criado na primeira volta; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal ReturnNewsLedger ReturnNewsBook()
    {
        ReturnNews ??= new ReturnNewsLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(ReturnNews));
        return ReturnNews;
    }

    /// <summary>Volta a nulo quando a última notícia acaba de correr (o mundo fica com os bytes de quem nunca viu uma volta).</summary>
    internal void TrimReturnNews()
    {
        if (ReturnNews is { Entries.Count: 0 }) ReturnNews = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(ReturnNews));
    }

    /// <summary>Restaura do snapshot.</summary>
    internal void RestoreReturnNews(ReturnNewsLedger? ledger)
    {
        ReturnNews = ledger is { Entries.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(ReturnNews));
    }
}
