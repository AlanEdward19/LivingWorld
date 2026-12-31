using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// Parte de PlayerInteractions — as propostas da vida e o que o jogador pede a ela (#955, #1065).
public static partial class PlayerInteractions
{
    /// <summary>As propostas abertas (de qualquer lugar), o que se pede a quem está ao lado e o que se decide por si.</summary>
    private static void LifeChoices(WorldState world, Npc npc, CellCoord at, List<InteractionOffer> offers)
    {
        foreach (var asked in LifeOffers.For(world, npc))
            offers.Add(Offer(LifeOffers.Kind, asked.Id, asked.Text, [LifeOffers.AcceptVerb, LifeOffers.DeclineVerb, LifeOffers.LaterVerb], at) with
            {
                Proposal = asked,
                Uses = [new OfferUse(LifeOffers.AcceptVerb, "Aceitar", 0, null, false), new OfferUse(LifeOffers.DeclineVerb, "Recusar", 0, null, false), new OfferUse(LifeOffers.LaterVerb, "Ver depois", 0, null, false)],
            });
        foreach (var person in offers.Where(o => o.Kind == "person" && o.Unnamed is null && o.Verbs.Contains("talk")).ToList())
            if (world.FindNpc(new NpcId(person.Id)) is { } other) Ask(person.Id, person.Label, new CellCoord(person.X, person.Y), LifeRequests.WithPerson(world, npc, other));
        Ask(LifeRequests.Self, "Sua vida", at, LifeRequests.ForSelf(world, npc));

        void Ask(long id, string label, CellCoord where, List<OfferUse> uses)
        {
            if (uses.Count > 0) offers.Add(Offer(LifeRequests.Kind, id, label, uses.ConvertAll(u => u.Id), where) with { Uses = uses });
        }
    }

    private static Result<InteractionResult> LifeAnswered(Result<string> answer, string kind, long id, string verb) =>
        answer.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", answer.Value)) : Fail(answer.Error!);

    private static Result<InteractionResult> LifeAsked(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        if (!Offers(world, npc).Any(o => o.Kind == LifeRequests.Kind && o.Id == id && o.Verbs.Contains(verb)))
            return Fail($"{PlayerCommands.Conflict} interact: {LifeRequests.Kind} {verb} fora do alcance ou indisponível agora");
        var said = LifeRequests.Do(world, ctx, npc, id, verb);
        if (!said.IsSuccess) return Fail(said.Error!);
        int cut = said.Value!.IndexOf('|');
        return Result<InteractionResult>.Ok(new InteractionResult(LifeRequests.Kind, id, verb, 0, 0, cut < 0 ? "done" : said.Value[..cut], said.Value[(cut + 1)..]));
    }
}
