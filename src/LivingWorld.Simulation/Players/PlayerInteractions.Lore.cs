using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #209: a porta e o trabalho para quem possui o corpo e não sabe onde ele mora nem o que ele faz (PossessorLore).
public static partial class PlayerInteractions
{
    /// <summary>A porta de uma moradia para quem não sabe qual é a do corpo: a mesma oferta na própria e nas dos outros.</summary>
    private static InteractionOffer UnsureDoorOffer(WorldState world, Npc npc, BuildingId building, CellCoord door)
    {
        string home = PossessorLore.RulesFor(world, npc)!.Text("enterHome");
        return Visits.RulesOf(world) is not null
            ? Offer("door", building.Value, "", [RingVerb, PossessorLore.HomeVerb], door) with
            {
                Uses = [new OfferUse(RingVerb, Visits.RingText(world), 0, null, false), new OfferUse(PossessorLore.HomeVerb, home, 0, null, false)],
            }
            : Offer("door", building.Value, "", ["enter", PossessorLore.HomeVerb], door);
    }

    private static bool OwnDwelling(WorldState world, Npc npc, long building) =>
        npc.Household is { } h && world.FindHousehold(h)?.Dwelling?.Value == building;

    /// <summary>Entrar como quem mora ali: na casa do corpo, entra (e passa a saber); na dos outros, fica à porta e quem convive estranha.</summary>
    private static Result<InteractionResult> EnterAsHome(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        if (OwnDwelling(world, npc, offer.Id))
        {
            var entering = Walk(world, ctx, npc, offer with { Verbs = ["enter"] });
            if (!entering.IsSuccess) return entering;
            var (_, note) = PossessorLore.ChooseHome(world, ctx, npc, new BuildingId(offer.Id), ringing: false);
            return Result<InteractionResult>.Ok(entering.Value! with { Verb = PossessorLore.HomeVerb, Outcome = entering.Value.Outcome ?? "done", Note = note });
        }
        if (PlayerCommands.PossessedByPower(world, npc) is { } taken) return Fail(taken.Error!);
        var (_, wrong) = PossessorLore.ChooseHome(world, ctx, npc, new BuildingId(offer.Id), ringing: false);
        return Result<InteractionResult>.Ok(new InteractionResult("door", offer.Id, PossessorLore.HomeVerb, 0, 0, "refused", wrong));
    }

    /// <summary>Tocou a campainha da própria casa: é a lacuna; agora sabe, e entra.</summary>
    private static Result<InteractionResult> RingOwnDoor(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        var entering = Walk(world, ctx, npc, offer with { Verbs = ["enter"] });
        if (!entering.IsSuccess) return entering;
        var (_, note) = PossessorLore.ChooseHome(world, ctx, npc, new BuildingId(offer.Id), ringing: true);
        return Result<InteractionResult>.Ok(entering.Value! with { Verb = RingVerb, Outcome = entering.Value.Outcome ?? "done", Note = note });
    }

    /// <summary>Escolheu o serviço no local de trabalho: o certo põe o corpo a trabalhar; o errado, não.</summary>
    private static Result<InteractionResult> ChooseCraft(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer, int? resourceId)
    {
        if (offer.Resources.FirstOrDefault(r => r.ResourceId == resourceId) is not { } chosen) return Fail("resourceId: escolha um dos serviços da oferta");
        // a ordem de trabalho vale antes de qualquer escrita: o comando recusado não muda o mundo (o replay confere a recusa)
        if (npc.ControllerId is not { } player) return Fail($"{PlayerCommands.NotFound} jogador não controla este NPC");
        if (PlayerCommands.ActRefusal(world, npc, ActionType.Work) is { } refused) return Fail(refused.Error!);
        var (right, note) = PossessorLore.ChooseCraft(world, ctx, npc, chosen.ResourceId);
        if (right) _ = PlayerCommands.Act(world, npc.Id, player, ActionType.Work);
        return Result<InteractionResult>.Ok(new InteractionResult(offer.Kind, offer.Id, PossessorLore.CraftVerb, 0, 0, right ? "done" : "refused", note));
    }
}
