using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #272: a campainha. Quem toca à porta do jogador aparece como oferta "visit" (receber ou mandar embora, com as frases do dado) a quem foi avisado; a porta de outra casa oferece tocar a campainha no lugar de entrar.
public static partial class PlayerInteractions
{
    public const string VisitKind = "visit";
    public const string RingVerb = "ring";

    /// <summary>O visitante à porta é a primeira oferta do corpo avisado (o E principal atende a porta), em qualquer ponto de dentro de casa ou do quintal.</summary>
    private static void VisitOffers(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        foreach (var guest in Visits.GuestsFor(world, npc)) // o visitante que já entrou: mandar embora, sem tirar o E principal de quem toca a campainha
            offers.Add(Offer(VisitKind, guest.Visitor.Id.Value, PossessorLore.NameFor(world, npc, guest.Visitor), ["dismiss"], guest.At) with { Uses = [new OfferUse("dismiss", PossessorLore.Mask(world, npc, guest.Visitor, guest.Send), 0, null, false)] });
        if (Visits.RingingFor(world, npc) is not { } ringing) return;
        offers.Insert(0, Offer(VisitKind, ringing.Visitor.Id.Value, PossessorLore.NameFor(world, npc, ringing.Visitor), ["receive", "send"], ringing.Doorstep)
            with
        { Uses = [new OfferUse("receive", PossessorLore.Mask(world, npc, ringing.Visitor, ringing.Receive), 0, null, false), new OfferUse("send", PossessorLore.Mask(world, npc, ringing.Visitor, ringing.Send), 0, null, false)] });
    }

    private static Result<InteractionResult> VisitAnswer(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer, string verb)
    {
        var answered = verb == "dismiss" ? Visits.Dismiss(world, ctx, npc, offer.Id) : Visits.Answer(world, ctx, npc, offer.Id, verb == "receive");
        if (!answered.IsSuccess) return Fail(answered.Error!);
        return Result<InteractionResult>.Ok(new InteractionResult(VisitKind, offer.Id, verb, 0, 0, answered.Value.Admitted ? "done" : "refused", answered.Value.Note));
    }

    /// <summary>Tocar a campainha: o NPC que atende decide; recebido, o corpo anda até a soleira e entra (o mesmo "ir até" da porta própria); recusado ou sem ninguém, fica na porta com o motivo.</summary>
    private static Result<InteractionResult> RingDoor(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer)
    {
        if (world.FindBuilding(new BuildingId(offer.Id)) is not { } building) return Fail($"{PlayerCommands.NotFound} visita: prédio ausente");
        bool yielding = npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action, Auto: true }; // #279: o passatempo por vontade cede, mas só a um comando que vale
        if (!yielding && PlayerTasks.Of(world, npc) is not null) return Fail($"{PlayerCommands.Conflict} visita: o corpo está ocupado");
        var rang = Visits.Ring(world, ctx, npc, building);
        if (!rang.IsSuccess) return Fail(rang.Error!);
        if (yielding) LivingWorld.Simulation.Objects.ObjectUsage.YieldAuto(world, ctx, npc);
        if (PlayerTasks.Of(world, npc) is not null) return Fail($"{PlayerCommands.Conflict} visita: o corpo está ocupado");
        if (!rang.Value.Admitted) return Result<InteractionResult>.Ok(new InteractionResult("door", offer.Id, RingVerb, 0, 0, "refused", rang.Value.Note));
        var entering = Walk(world, ctx, npc, offer with { Verbs = ["enter"] });
        return entering.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult("door", offer.Id, RingVerb, 0, 0, entering.Value!.Outcome ?? "done", rang.Value.Note)) : entering;
    }
}
