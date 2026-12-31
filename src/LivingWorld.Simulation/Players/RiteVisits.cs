using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;

namespace LivingWorld.Simulation.Players;

/// <summary>#1279: o ritual que chega a quem sabe tratar e é conduzido por um jogador (ele recebe o pedido e responde), e o que se faz dentro da cela: a guarda deixa quem trata entrar de
/// dia, e quem está preso não sai.</summary>
internal static class RiteVisits
{
    /// <summary>O pedido, entre as propostas do jogador.</summary>
    internal const string Offer = "rite";
    private const int FromHour = 7, UntilHour = 21, AnswerHours = 6;

    /// <summary>Está na cadeia da cidade (à espera da corte ou cumprindo pena), e não num asilo, num esconderijo nem num cativeiro.</summary>
    internal static bool InCell(WorldState world, Npc body) =>
        world.Crime?.CaptivityOf(body.Id.Value) is null && world.Crime?.Court?.CustodyOf(body.Id.Value) is { Kind: CustodyKind.Awaiting or CustodyKind.Sentence };

    /// <summary>A guarda deixa entrar quem vem tratá-lo agora.</summary>
    internal static bool LetsIn(WorldState world, Npc body) => InCell(world, body) && world.CurrentDate.Hour is >= FromHour and < UntilHour;

    /// <summary>Quem sabe tratar é conduzido, pode ir agora e ainda não disse que não a este pedido.</summary>
    internal static bool Asks(WorldState world, Npc seeker, Npc healer, Npc body) =>
        healer.ControllerId is not null && healer.Id != seeker.Id && !PossessionTreatment.Held(world, healer) && healer.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep
        && !LifeOffers.Declined(world, healer, Offer, seeker.Id.Value, body.Id.Value);

    /// <summary>O jogador já disse sim? O sim se gasta aqui; sem resposta, o pedido fica com ele por algumas horas.</summary>
    internal static bool Agreed(WorldState world, PossessionRite rules, Npc seeker, Npc healer, Npc body)
    {
        if (LifeOffers.Agreed(world, healer, Offer, seeker.Id.Value, body.Id.Value) is { } yes)
        {
            LifeOffers.Spend(world, yes);
            return true;
        }
        string pay = healer.Household == seeker.Household || rules.Fee <= 0 ? "sem paga, é da sua casa" : $"paga {rules.Fee} moedas";
        LifeOffers.Propose(world, Offer, healer, seeker, $"{{who}} pede que você trate {body.Name}", $"Você passa {rules.Hours} horas no ritual; {pay}.",
            rules.Fee, body.Id.Value, urgent: true, untilTick: world.CurrentDate.TotalHours + AnswerHours);
        return false;
    }

    /// <summary>O jogador aceitou: o sim vale até quem pediu passar de novo, na hora seguinte.</summary>
    internal static string? Accept(WorldState world, Npc healer, long seeker, long body)
    {
        if (world.Possession?.CaseOf(body) is not { Stage: RiteStage.Waiting }) return "já não precisam de você para isso";
        LifeOffers.Agree(world, healer, Offer, seeker, body, 0, world.CurrentDate.TotalHours + AnswerHours);
        return null;
    }
}
