using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as propostas da vida a quem um jogador conduz (#955).
public sealed partial class WorldState
{
    /// <summary>Propostas abertas e respostas que ainda valem. Nulo enquanto não há nenhuma: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LifeOfferLedger? LifeOffers { get; private set; }

    /// <summary>O livro, criado na primeira proposta; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal LifeOfferLedger LifeOfferBook()
    {
        LifeOffers ??= new LifeOfferLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(LifeOffers));
        return LifeOffers;
    }

    /// <summary>Restaura do snapshot.</summary>
    internal void RestoreLifeOffers(LifeOfferLedger? ledger)
    {
        LifeOffers = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(LifeOffers));
    }
}
