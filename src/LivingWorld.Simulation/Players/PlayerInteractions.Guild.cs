using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #813: a organização de quem se conduz. Entrar, sair e pagar a cota são escolha do jogador; quem admite são os membros que o conhecem,
// pela mesma regra dos moradores. Pedir e saber de quem está lá dentro é com um membro ao lado; sair e pagar, em qualquer lugar.
public static partial class PlayerInteractions
{
    public const string GuildKind = "organization";

    private static void GuildOffers(WorldState world, Npc npc, CellCoord at, List<InteractionOffer> offers)
    {
        if (world.Organizations is not { } ledger || world.OrganizationRules is not { } rules) return;
        foreach (var organization in ledger.All)
        {
            if (!organization.IsActive || organization.City != npc.City || rules.Find(organization.Type) is not { } type) continue;
            string name = type.Name ?? type.Id;
            var uses = new List<OfferUse>();
            bool member = organization.Has(npc.Id.Value);
            bool company = MemberAtHand(world, organization, npc, at);
            if (member)
            {
                long due = OrganizationSystem.DuesOf(world, type, organization, npc);
                if (due > 0) uses.Add(new OfferUse("dues", string.Create(CultureInfo.InvariantCulture, $"Pagar a cota da {name}: {due}"), 0, null, false));
                uses.Add(new OfferUse("leave", $"Sair da {name}", 0, null, false));
            }
            else if (company && OrganizationMechanic.Ineligible(world, type, organization.City, organization.Profession, npc) is null)
                uses.Add(new OfferUse("ask", $"Pedir para entrar na {name}", 0, null, false));
            // #1504: quem empresta a juro alto fala disso com quem está no aperto; quem já deve pode pagar tudo de uma vez
            if (company && Loansharks.OwedBy(world, npc.Id.Value) is { } owed && owed.Family == organization)
                uses.Add(new OfferUse("repay", string.Create(CultureInfo.InvariantCulture, $"Pagar tudo o que deve: {owed.Debt.Balance}"), 0, null, false));
            else if (company && Loansharks.Of(world, organization) is { } lends && Loansharks.Terms(world, organization, lends, npc) is { } loan)
                uses.Add(new OfferUse("borrow", string.Create(CultureInfo.InvariantCulture, $"Pegar {loan} emprestado e devolver {Loansharks.Due(lends, loan)} em {lends.TermMonths} meses"), 0, null, false));
            // #1504: de quem vive escondido ninguém de fora pergunta: a pergunta já diria quem ele é
            if (member || company && type is { Racket: null, Side: null }) uses.Add(new OfferUse("news", $"Perguntar como vai a {name}", 0, null, false));
            if (uses.Count > 0) offers.Add(Offer(GuildKind, organization.Id, name, uses.Select(u => u.Id).ToList(), at) with { Uses = uses });
        }
    }

    /// <summary>Um membro acordado a uma conversa de distância, no mesmo lugar.</summary>
    private static bool MemberAtHand(WorldState world, Organization organization, Npc npc, CellCoord at)
    {
        foreach (var member in organization.Members)
            if (member.Npc != npc.Id.Value && world.FindNpc(new NpcId(member.Npc)) is { IsAlive: true, IsAway: false, CurrentAction: not Domain.Behavior.ActionType.Sleep } other
                && other.Interior?.Building == npc.Interior?.Building && Chebyshev(PlayerGround.PoseOf(world, other), at) <= 2) return true;
        return false;
    }

    private static Result<InteractionResult> GuildInteract(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer, string verb)
    {
        var organization = world.Organizations!.Find(offer.Id)!;
        var type = world.OrganizationRules!.Find(organization.Type)!;
        Result<InteractionResult> Said(string note, long value = 0) =>
            Result<InteractionResult>.Ok(new InteractionResult(GuildKind, offer.Id, verb, 0, value, "done", note));
        switch (verb)
        {
            case "news":
                return Said(NewsOf(world, organization, offer.Label));
            case "ask":
                if (OrganizationMechanic.Refusal(world, ctx, type, organization, npc) is { } why) return Fail($"{PlayerCommands.Conflict} interact: {why}");
                var admitted = OrganizationMechanic.Admit(world, ctx, organization.Id, npc);
                return admitted.IsSuccess ? Said($"Você entrou na {offer.Label}") : Fail(admitted.Error!);
            case "borrow": // #1504
                return Loansharks.PlayerBorrows(world, ctx, npc, organization) is { } lent ? Said("O dinheiro é seu. Todo mês alguém vem buscar a parcela", lent)
                    : Fail($"{PlayerCommands.Conflict} interact: a família já não empresta a você");
            case "repay": // #1504
                long whole = Loansharks.OwedBy(world, npc.Id.Value)?.Debt.Balance ?? 0;
                return Loansharks.PlayerPays(world, ctx, npc, whole) is { } cannot ? Fail($"{PlayerCommands.Conflict} interact: {cannot}") : Said("Você não deve mais nada à família", whole);
            case "leave":
                long left = ctx.LogEvent(WorldEventKind.OrganizationLeft, $"{organization.Id}|{npc.Id.Value}|{organization.Type}", sourceSystem: OrganizationMechanic.SourceSystem);
                OrganizationMechanic.Depart(world, ctx, organization, npc.Id.Value, left);
                return Said($"Você saiu da {offer.Label}");
            default:
                long due = OrganizationSystem.DuesOf(world, type, organization, npc);
                if (due <= 0 || !npc.TryDebitWallet(new Money(due)).IsSuccess) return Fail($"{PlayerCommands.Conflict} interact: não há cota a pagar agora");
                organization.Credit(new Money(due));
                return Said($"Você pagou a cota da {offer.Label}", due);
        }
    }

    private static string NewsOf(WorldState world, Organization organization, string name)
    {
        string leader = organization.CurrentLeader is { } id && world.FindNpc(new NpcId(id)) is { } head ? $"quem lidera é {head.Name}" : "sem líder";
        double regard = organization.Reputation - Organization.NeutralReputation;
        string standing = regard >= 3 ? "é bem vista na cidade" : regard <= -3 ? "é mal vista na cidade" : "tem o nome de qualquer um na cidade";
        return string.Create(CultureInfo.InvariantCulture, $"{name}: {organization.Members.Count} membros, {leader}, {organization.Treasury.Amount} na caixa, {standing}");
    }
}
