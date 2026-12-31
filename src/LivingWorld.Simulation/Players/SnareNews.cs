using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: quem caiu numa armadilha sem saber de quem era, e só depois ouviu contar quem a armou. A notícia vale como saber na hora: medo e raiva, mágoa,
/// caso para a justiça e, se o culpado está à vista, a reação da pessoa. Quem ouve acredita no nome que lhe disseram, certo ou trocado no caminho.</summary>
internal static class SnareNews
{
    internal const string Motive = "vinganca", NoticeKind = "snare-news";

    /// <summary>Caiu, feriu-se e não sabe de quem foi: o mundo guarda até o caso prescrever. Se já lhe tinham contado um nome, é nele que ele põe a culpa.</summary>
    internal static void Fell(WorldState world, TickContext ctx, Npc npc, long by, long news, int harm)
    {
        if (by == npc.Id.Value) return;
        world.SetSprung([.. world.Snares?.Sprung ?? [], new SprungSnare(npc.Id.Value, by, news, ctx.CurrentTick, harm, npc.CurrentLocation)]);
        if (npc.IsAlive && npc.Psyche?.Heard is { } heard)
            foreach (var told in heard.ToList()) Heard(world, ctx, npc, told);
    }

    /// <summary>Ouviu contar quem armou: se foi nela que ele caiu, ou alguém da família morreu, passa a saber.</summary>
    internal static void Heard(WorldState world, TickContext ctx, Npc hearer, in HeardFact told)
    {
        if (told.What != WorldEventKind.SnareSet || told.Who < 0 || told.Who == hearer.Id.Value || world.Snares?.Sprung is not { } sprung
            || world.FindNpc(new NpcId(told.Who)) is not { IsAlive: true } accused) return;
        foreach (var fall in sprung.ToList())
        {
            if (fall.News != told.Fact) continue;
            if (fall.Victim == hearer.Id.Value)
            {
                world.SetSprung(world.Snares!.Sprung!.Where(f => f != fall));
                Knows(world, ctx, hearer, hearer, accused, fall);
            }
            else if (world.FindNpc(new NpcId(fall.Victim)) is { IsAlive: false } dead && Violence.KinOf(world, dead).Exists(k => k.Id == hearer.Id)) Knows(world, ctx, hearer, dead, accused, fall);
        }
    }

    private static void Knows(WorldState world, TickContext ctx, Npc who, Npc victim, Npc accused, SprungSnare fall)
    {
        bool own = who.Id == victim.Id;
        long now = ctx.CurrentTick;
        world.AddNpcMemory(who.Id, MemoryCategory.Episodic, $"{who.Name} soube que foi {accused.Name} quem armou o chão em que {(own ? "caiu" : $"{victim.Name} morreu")}",
            70, now, [accused.Id], fall.At, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger, accused.Id);
        if (who.ControllerId is not null && !CriticalNeeds.FreeWillOn(world, who)) // o corpo do jogador fica sabendo; o que fazer é com ele
        {
            if (CareerWork.CatalogOf(world) is not { } catalog) return;
            world.CareersLedger().Notify(world.CurrentDate.TotalMilliseconds, who.Id.Value, who.Household?.Value ?? 0, NoticeKind,
                own ? $"Foi {accused.GivenName} quem armou o chão em que você caiu" : $"Foi {accused.GivenName} quem armou o chão em que {victim.GivenName} morreu", 0, null, catalog.Rules.NoticeKeep);
            world.CareersChanged();
            return;
        }

        if (world.CrimeOn) Justice.OnNews(world, ctx, own ? CrimeKind.Assault : CrimeKind.Homicide, fall, accused, who, Motive);
        if (!own)
        {
            if (world.CrimeOn) DeathNews.KinMurdered(world, who, victim, accused.Id.Value, world.CrimeRules!.Violence.KinKilledGrudge, now, fall.At);
            return;
        }

        world.GetOrCreateRelationship(new RelationshipKey(who.Id, accused.Id), now).ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        if (world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, who, LifeEventKind.Violence, accused.Id.Value, now, place: fall.At);
        if (world.CrimeOn) Violence.AddGrudge(world, who.Id.Value, accused.Id.Value, "agressao", world.CrimeRules!.Violence.AssaultGrudge, now);
        Impacts.Faces(world, ctx, who, accused);
    }

    /// <summary>O que já prescreveu some.</summary>
    internal static void Forget(WorldState world, long now)
    {
        if (world.Snares?.Sprung is not { } sprung) return;
        long lasts = (long)(world.CrimeRules?.Justice.CaseLifeDays ?? HighSpeed.SnareDays) * world.Calendar.HoursPerDay;
        if (sprung.Exists(f => now - f.Tick > lasts)) world.SetSprung(sprung.Where(f => now - f.Tick <= lasts));
    }
}
