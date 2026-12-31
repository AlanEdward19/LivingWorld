using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#305: o dom que se usa numa interação social (<see cref="SocialGift"/>): quem o porta alivia quem está doente. O poder é o do bloco <c>Extraordinary</c>, usado pelo mesmo caminho do painel de poderes
/// (<see cref="PowerCommands.Use"/>: alcance, recarga e custo no corpo); aqui só se decide quem oferece, quem procura e quando não vale. A mesma regra para jogador e NPC.</summary>
internal static class SocialGifts
{
    private const long HourMs = WorldMillis.PerHour;

    /// <summary>Quem procurou e não achou só sai de novo depois disto; quem foi recusado não insiste antes disto.</summary>
    private const long AgainMs = 24 * HourMs;

    private static bool Carries(WorldState world, Npc npc, string power) =>
        world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { IsManifested: true } carrier && PowerEffects.Has(world, carrier, power);

    /// <summary>O motor pode usar o dom por esta pessoa: ninguém a conduz, ou é um corpo possuído com o livre-arbítrio ligado. O personagem próprio do jogador, nunca (#1187, #1299): benzer é ordem dele.</summary>
    internal static bool OwnWill(WorldState world, Npc npc) => npc.ControllerId is null || !BodyCare.IsOwn(npc) && CriticalNeeds.FreeWill(world, npc);

    private static (Npc Bearer, Npc Sick) Roles(SocialGift gift, Npc actor, Npc target) => gift.By == SocialGift.Actor ? (actor, target) : (target, actor);

    /// <summary>Os dons que <paramref name="npc"/> porta e alguma interação do catálogo usa, com a recarga de cada um.</summary>
    internal static List<GiftView> Of(WorldState world, Npc npc)
    {
        var gifts = new List<GiftView>();
        if (SocialInteractions.CatalogOf(world) is not { } catalog || world.CarrierOf(npc.Id) is not { } carrier) return gifts;
        foreach (var def in catalog.Interactions)
            if (def.Gift is { } gift && gifts.All(g => g.PowerId != gift.Power) && Carries(world, npc, gift.Power))
                gifts.Add(new GiftView(gift.Power, world.Extraordinary.Descriptors.FirstOrDefault(d => d.Id == gift.Power)?.Name ?? gift.Power, PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(gift.Power))));
        return gifts;
    }

    /// <summary>A interação de dom só existe para o par em que alguém o porta (o menu não promete o que ninguém ali sabe fazer).</summary>
    internal static bool Fits(WorldState world, SocialInteractionDef def, Npc actor, Npc target) =>
        def.Gift is not { } gift || Carries(world, Roles(gift, actor, target).Bearer, gift.Power);

    /// <summary>Por que o dom não vale agora entre os dois, na frase do dado; nulo se vale. Não muda nada.</summary>
    internal static string? Refusal(WorldState world, SocialGift gift, Npc actor, Npc target, long nowMs)
    {
        var (bearer, sick) = Roles(gift, actor, target);
        if (!Carries(world, bearer, gift.Power)) return Text(gift, "resting", bearer, sick);
        if (!Illness.CanEase(world, sick, nowMs)) return Text(gift, Illness.CaseOf(world, sick) is { EasedMs: > 0 } ? "eased" : "notSick", bearer, sick);
        return Spent(world, gift, bearer) is { } spent ? Text(gift, spent, bearer, sick) : null;
    }

    /// <summary>O dom ainda se recupera (<c>resting</c>) ou o corpo de quem o tem não paga o custo (<c>tired</c>); nulo se ele pode usar.</summary>
    private static string? Spent(WorldState world, SocialGift gift, Npc bearer) =>
        world.CarrierOf(bearer.Id) is { } carrier && PowerCasts.ReadyInMs(world, carrier, PowerCasts.TimerKey(gift.Power)) > 0 ? "resting"
        : PowerCommands.UseRefusal(world, new TickContext(world, world.Rng, world.Scheduler), bearer, gift.Power) is not null ? "tired" : null;

    /// <summary>{actor} é quem tem o dom e {target} o doente nas frases do dado.</summary>
    private static string Text(SocialGift gift, string key, Npc bearer, Npc sick) => SocialInteractions.Format(gift.Texts[key], bearer.Name, sick.Name, 0, null);

    /// <summary>A interação chegou ao fim: o dom é usado de verdade, com o custo e a recarga do poder. Falso se já não valia (sarou no meio, o corpo cansou): nada a contar.</summary>
    internal static bool Give(WorldState world, TickContext ctx, SocialInteractionDef def, Npc actor, Npc target)
    {
        if (def.Gift is not { } gift) return true;
        var (bearer, sick) = Roles(gift, actor, target);
        return PowerCommands.Use(world, ctx, bearer, gift.Power, sick.Id, null) is { IsSuccess: true, Value.Applied: true };
    }

    /// <summary>Quem ninguém conduz, com um doente e um dom ao alcance: quem o tem oferece, quem está doente pede (só a quem usa o dom por conta própria, <see cref="OwnWill"/>; o personagem próprio que espera a ordem também não é benzido sem pedir, #1187). A vontade (<c>Will</c>) é decidida uma vez por doença e par; recusado, não insiste no dia.
    /// Sem doença no mundo, ou sem interação de dom no catálogo, custa a leitura de uma lista vazia.</summary>
    internal static bool TryInitiate(WorldState world, TickContext ctx, Npc npc, SocialCatalog catalog, long nowMs)
    {
        if (world.Illness is not { Cases.Count: > 0 } ledger || !world.Extraordinary.Enabled) return false;
        bool bears = world.CarrierOf(npc.Id) is not null;
        if (!bears && ledger.CaseOf(npc.Id.Value) is null) return false; // nem doente nem com dom: nada a oferecer nem a pedir
        for (int i = 0; i < ledger.Cases.Count; i++) // por índice: uma recusa pode mudar o livro
        {
            var c = ledger.Cases[i];
            if (!bears && c.Npc != npc.Id.Value) continue; // sem dom, só a própria doença interessa
            if (c.EasedMs != 0 || nowMs < c.OnsetMs || world.FindNpc(new NpcId(c.Npc)) is not { IsAlive: true } sick || sick.City != npc.City) continue;
            double felt = Illness.FeltNow(world, sick, nowMs);
            foreach (var def in catalog.Interactions)
            {
                if (def.Gift is not { } gift || felt < gift.FeltAbove) continue;
                if (gift.By == SocialGift.Actor)
                {
                    if (sick.Id != npc.Id && !BodyCare.Waits(world, sick) && OwnWill(world, npc) && Carries(world, npc, gift.Power) && Ask(world, ctx, catalog, def, gift, npc, sick, c, nowMs)) return true;
                }
                else if (sick.Id == npc.Id)
                    for (int k = 0; k < world.ExtraordinaryCarriers.Count; k++) // por índice: o pedido assenta a conversa vencida de quem tem o dom, e o uso troca o registro dele nesta lista
                        if (world.ExtraordinaryCarriers[k] is var carrier && carrier.CarrierId != npc.Id && world.FindNpc(carrier.CarrierId) is { IsAlive: true } bearer && OwnWill(world, bearer) && bearer.City == npc.City && Carries(world, bearer, gift.Power)
                            && Ask(world, ctx, catalog, def, gift, npc, bearer, c, nowMs)) return true;
            }
        }

        return false;
    }

    private static bool Ask(WorldState world, TickContext ctx, SocialCatalog catalog, SocialInteractionDef def, SocialGift gift, Npc actor, Npc target, IllnessCase c, long nowMs) =>
        !Refused(world, def, actor, target, nowMs) && Wants(world, ctx, catalog, def, gift, actor, target, c, nowMs)
        && SocialInteractions.Unavailable(world, catalog, def, actor, target, nowMs) is null && SocialInteractions.Start(world, ctx, actor, target, def.Id).IsSuccess;

    private static bool Refused(WorldState world, SocialInteractionDef def, Npc actor, Npc target, long nowMs) =>
        world.Relationships.TryGetValue(new RelationshipKey(actor.Id, target.Id), out var mine) && mine.LastSocial == def.Id && !mine.LastSocialAccepted && nowMs - mine.LastSocialMs < AgainMs;

    /// <summary>A vontade de quem começa: a chance do dado contra um sorteio fixo do par e desta doença (perguntar de novo não muda a resposta; a fé e o laço, sim).</summary>
    private static bool Wants(WorldState world, TickContext ctx, SocialCatalog catalog, SocialInteractionDef def, SocialGift gift, Npc actor, Npc target, IllnessCase c, long nowMs) =>
        SocialInteractions.EvaluateAccept(world, catalog, gift.Will, actor, target, nowMs).Chance is > 0 and var chance
        && ctx.OneShot($"gift-{def.Id}-{actor.Id.Value}-{target.Id.Value}-{c.InfectedMs}").NextDouble() * 100 < chance;

    /// <summary>A visita que veio pelo dom entrou: pede a quem o tem na casa (só a quem usa o dom por conta própria, <see cref="OwnWill"/>: o jogador já soube a que ela veio e usa se quiser). Verdadeiro se começou.</summary>
    internal static bool AskOnArrival(WorldState world, TickContext ctx, Npc visitor, IEnumerable<NpcId> hosts, string purpose)
    {
        if (SocialInteractions.CatalogOf(world)?.Find(purpose) is not { Gift: { } gift } def) return false;
        foreach (var id in hosts)
            if (world.FindNpc(id) is { IsAlive: true } bearer && OwnWill(world, bearer) && Carries(world, bearer, gift.Power) && SocialInteractions.Start(world, ctx, visitor, bearer, def.Id) is { IsSuccess: true, Value.Accepted: true }) return true;
        return false;
    }

    /// <summary>O doente em casa que quer (<see cref="Wants"/>) sai para a casa de quem tem o dom, a até <c>VisitM</c> metros porta a porta, como uma visita com motivo. Verdadeiro se saiu.</summary>
    internal static bool Seek(WorldState world, TickContext ctx, Npc npc, IllnessCase c, double felt, long nowMs)
    {
        if (c.EasedMs != 0 || npc.ControllerId is not null || !world.Extraordinary.Enabled || c.SoughtMs > 0 && nowMs - c.SoughtMs < AgainMs || SocialInteractions.CatalogOf(world) is not { } catalog) return false;
        foreach (var def in catalog.Interactions)
        {
            if (def.Gift is not { By: SocialGift.Target, VisitM: > 0 } gift || felt < gift.FeltAbove) continue;
            for (int k = 0; k < world.ExtraordinaryCarriers.Count; k++) // em ordem de id; por índice, como em TryInitiate
            {
                var carrier = world.ExtraordinaryCarriers[k];
                if (world.FindNpc(carrier.CarrierId) is not { IsAlive: true } bearer || bearer.Id == npc.Id || bearer.City != npc.City || bearer.Household == npc.Household
                    || Refusal(world, gift, npc, bearer, nowMs) is not null || Refused(world, def, npc, bearer, nowMs) || !Wants(world, ctx, catalog, def, gift, npc, bearer, c, nowMs)
                    || !Visits.SeekOut(world, ctx, npc, bearer, def.Id, gift.VisitM, nowMs)) continue;
                c.SoughtMs = nowMs;
                world.IllnessChanged();
                return true;
            }
        }

        return false;
    }
}
