using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Careers;

/// <summary>#357 (AD-307): a conversa no posto de trabalho, pelo dado <c>Social.rules.work</c> (<see cref="WorkTalkRules"/>). Quem trabalha com o corpo no posto (o cargo no local: o comerciante no
/// mercado, o marceneiro na loja) troca umas palavras com o freguês no balcão (<see cref="AtCounter"/>: a compra do mercado, da roupa, do remédio) e com o colega do mesmo posto na pausa do turno
/// (<see cref="AtBreak"/>). Pela chance <c>want</c> (os termos da aceitação, o mesmo sorteio para jogador e NPC), uma por par a cada <c>cooldownMin</c>; aceita, os efeitos do dado nos dois e o contato
/// do par (<see cref="SocialInteractions.NoteContact"/>; não a "última conversa", que segura a visita da noite). O custo é realista e curto: a do balcão tira <c>pauseMin</c> do tempo trabalhado de quem atende (a pausa do turno já é folga). Ninguém sai do posto.</summary>
public static class WorkTalk
{
    private const long MinuteMs = 60_000L;

    private static WorkTalkRules? RulesOf(WorldState world) => world.ObjectCatalog?.Social?.Rules.Work;

    /// <summary>O cargo no local de <paramref name="npc"/> com o corpo no posto agora, no empregador <paramref name="employer"/>; nulo fora disso (#491: também no chamado de fora do mapa).</summary>
    private static CareerJob? OnPost(WorldState world, Npc npc, long employer, long atMs) =>
        CareerWork.OnSiteOf(world, npc) is { Job: { ArriveMs: > 0, OnPost: true, CallBackMs: 0 } job } && job.Employer == employer && job.ArriveMs <= atMs && atMs < job.WorkEndMs ? job : null;

    /// <summary>O freguês <paramref name="customer"/> chegou ao balcão de <paramref name="store"/>: conversa com quem atende ali, no posto (o corpo no lugar do posto, no horário: <see cref="CareerJob.OnPost"/>).</summary>
    public static void AtCounter(WorldState world, Npc customer, Workplace store, long nowMs)
    {
        if (RulesOf(world) is not { } rules || SocialInteractions.CatalogOf(world) is not { } catalog || !customer.IsAlive) return;
        foreach (var id in store.Employees.OrderBy(e => e.Value))
        {
            if (id == customer.Id || world.FindNpc(id) is not { IsAlive: true } clerk || OnPost(world, clerk, store.Id.Value, nowMs) is not { } job) continue;
            if (!Talk(world, catalog, rules, customer, clerk, nowMs, "counter")) continue;
            if (rules.PauseMin > 0)
            {
                job.WorkedMs = Math.Max(0, job.WorkedMs - rules.PauseMin * MinuteMs); // a pausa curta de quem atende: não é tempo de serviço
                world.CareersChanged();
            }
        }
    }

    /// <summary>#1027: o freguês e quem vende na barraca da feira trocam umas palavras, pela mesma regra do balcão.</summary>
    internal static void AtStall(WorldState world, Npc customer, Npc seller, long nowMs)
    {
        if (RulesOf(world) is { } rules && SocialInteractions.CatalogOf(world) is { } catalog && customer.IsAlive) Talk(world, catalog, rules, customer, seller, nowMs, "counter");
    }

    /// <summary>A pausa do turno de <paramref name="npc"/> (em <paramref name="atMs"/>) no posto: conversa com o colega do mesmo empregador que está no posto nessa hora.</summary>
    public static void AtBreak(WorldState world, Npc npc, CareerJob job, long atMs, long nowMs)
    {
        if (RulesOf(world) is not { } rules || SocialInteractions.CatalogOf(world) is not { } catalog || world.Careers is not { } ledger || !npc.IsAlive || OnPost(world, npc, job.Employer, atMs) is null) return;
        foreach (var other in ledger.Jobs.OrderBy(j => j.Npc))
        {
            if (other.Npc == npc.Id.Value || other.Employer != job.Employer || world.FindNpc(new NpcId(other.Npc)) is not { IsAlive: true } colleague || OnPost(world, colleague, job.Employer, atMs) is null) continue;
            Talk(world, catalog, rules, npc, colleague, Math.Min(atMs, nowMs), "break");
        }
    }

    private static bool Talk(WorldState world, SocialCatalog catalog, WorkTalkRules rules, Npc actor, Npc target, long nowMs, string where)
    {
        if (SocialInteractions.HoursSinceContact(world, actor, target, nowMs) < (rules.CooldownMin + 59) / 60) return false; // o contato do par conta em horas cheias
        double chance = SocialInteractions.EvaluateAccept(world, catalog, rules.Want, actor, target, nowMs).Chance;
        if (chance <= 0 || chance < 100 && world.Rng.OneShot($"work-talk-{where}-{actor.Id.Value}-{target.Id.Value}-{nowMs}").NextDouble() * 100.0 >= chance) return false;
        SocialInteractions.ApplyEffects(world, rules.Effects, actor, target, 1.0, nowMs, rules.Interaction);
        SocialInteractions.NoteContact(world, actor, target, nowMs); // contato, não "a última conversa do par": quem trocou palavras no balcão ainda pode querer visitar à noite
        return true;
    }
}
