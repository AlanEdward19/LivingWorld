using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Afterlife;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — quem pode voltar, quem assombra e quem lembra de outra vida (#217, ADR-0079).
public sealed partial class WorldState
{
    /// <summary>Nulo enquanto nenhum poder do mundo alcança a morte: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AfterlifeLedger? Afterlife { get; private set; }

    internal AfterlifeRules AfterlifeRulesNow => Extraordinary.Afterlife ?? AfterlifeRules.Default;

    /// <summary>O livro, criado na primeira escrita; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal AfterlifeLedger AfterlifeBook()
    {
        Afterlife ??= new AfterlifeLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(Afterlife));
        return Afterlife;
    }

    /// <summary>Volta a nulo quando o último registro sai.</summary>
    internal void TrimAfterlife()
    {
        if (Afterlife is { IsEmpty: true }) Afterlife = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Afterlife));
    }

    /// <summary>Restaura do snapshot.</summary>
    internal void RestoreAfterlife(AfterlifeLedger? ledger)
    {
        Afterlife = ledger is { IsEmpty: false } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Afterlife));
    }
}
