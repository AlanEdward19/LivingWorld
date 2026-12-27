using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a pequena que ficou só fora de casa (#201).
public sealed partial class WorldState
{
    /// <summary>As que ainda não andam e ficaram sem quem as levava. Nulo enquanto não há nenhuma: omitido do snapshot e do hash, e nada roda.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrandedLedger? Stranded { get; private set; }

    /// <summary>O livro, criado na primeira; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal StrandedLedger StrandedBook()
    {
        Stranded ??= new StrandedLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(Stranded));
        return Stranded;
    }

    /// <summary>Volta a nulo quando não há mais nenhuma.</summary>
    internal void TrimStranded() => RestoreStranded(Stranded);

    /// <summary>Restaura do snapshot.</summary>
    internal void RestoreStranded(StrandedLedger? ledger)
    {
        Stranded = ledger is { Children.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Stranded));
    }
}
