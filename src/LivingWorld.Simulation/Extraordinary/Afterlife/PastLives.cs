using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>A outra vida que uma criança lembra (#217, ADR-0076): os tokens <c>soul.keep-memories</c> e <c>soul.keep-bonds</c> dizem quanto
/// passa além dos traços e habilidades do <c>npc.reincarnate</c>. O que passou fica guardado até a idade em que a criança reconhece
/// o lugar onde morreu e as pessoas que amava, quando os vê; quem é reconhecido acolhe ou estranha.</summary>
internal static class PastLives
{
    private const int CheckEveryHours = 5; // não divide o dia: cada checagem cai noutra hora, e a criança é vista acordada

    /// <summary>O que passa do moribundo, já com a perda declarada; nulo se o poder não guarda nada além do que já passava.</summary>
    internal static PastLifeKept? Keep(WorldState world, Npc npc)
    {
        int memories = Math.Min(100, SoulMechanic.Declared(world, npc, SoulMechanic.KeepMemories));
        int bonds = Math.Min(100, SoulMechanic.Declared(world, npc, SoulMechanic.KeepBonds));
        if (memories == 0 && bonds == 0) return null;
        int most = world.AfterlifeRulesNow.MemoriesKept;
        double part = bonds / 100.0;
        var ties = bonds == 0 ? [] : world.Relationships.Where(r => r.Key.From == npc.Id && r.Value.Trust + r.Value.Affection > 0)
            .OrderByDescending(r => r.Value.Trust + r.Value.Affection).ThenBy(r => r.Key.To.Value).Take(most)
            .Select(r => new KeptBond(r.Key.To.Value, r.Value.Trust * part, r.Value.Affection * part, r.Value.Respect * part))
            .OrderBy(b => b.Person).ToList();
        // só as lembranças que entram no estado do mundo: as voláteis não são as mesmas num mundo reaberto
        var told = memories == 0 ? [] : world.CanonicalMemories.Where(m => m.OwnerId == npc.Id)
            .OrderByDescending(m => m.Importance).ThenBy(m => m.Id).Take(most)
            .Select(m => new KeptMemory(m.Content, m.Importance * memories / 100)).ToList();
        var lived = memories == 0 || npc.Psyche is null ? [] : npc.Psyche.Memories
            .OrderByDescending(m => m.Salience).ThenBy(m => m.Tick).ThenBy(m => m.Kind).Take(most)
            .Select(m => m with { Salience = m.Salience * memories / 100 }).Where(m => m.Salience > 0).ToList();
        return new PastLifeKept(ties, told, lived);
    }

    internal static void Begin(WorldState world, TickContext ctx, Npc child, Npc donor, PastLifeKept kept)
    {
        world.AfterlifeBook().PastLives.Add(new PastLifeEntry
        {
            Child = child.Id.Value,
            Donor = donor.Id.Value,
            X = donor.CurrentLocation.X,
            Y = donor.CurrentLocation.Y,
            Kept = kept,
        });
        ctx.ScheduleEvent(ctx.CurrentTick + (long)world.AfterlifeRulesNow.RecallFromAge * world.Calendar.HoursPerYear + 1,
            AfterlifeSystem.SystemName, AfterlifeSystem.Payload(AfterlifeSystem.Recall, child.Id.Value));
    }

    /// <summary>A checagem, na idade de lembrar: o lugar, ou uma pessoa por vez, quando a criança os vê.</summary>
    internal static void Check(WorldState world, TickContext ctx, long id)
    {
        if (world.Afterlife?.PastLifeOf(id) is not { } life) return;
        var child = world.FindNpc(new NpcId(id));
        bool grown = child is null || child.AgeYears(world.CurrentDate) > world.AfterlifeRulesNow.RecallToAge;
        if (child is not { IsAlive: true } || grown || life.PlaceKnown && life.Kept.Bonds.Count == 0)
        {
            world.AfterlifeBook().PastLives.Remove(life); // o que não reconheceu até aqui se apaga
            world.TrimAfterlife();
            return;
        }

        if (world.FindNpc(new NpcId(life.Donor)) is { } donor)
        {
            var at = child.CurrentLocation;
            if (!life.PlaceKnown && Math.Max(Math.Abs(at.X - life.X), Math.Abs(at.Y - life.Y)) <= world.Players.SightCells)
                KnowPlace(world, ctx, life, child, donor);
            else if (life.Kept.Bonds.FirstOrDefault(b => b.Person != id && world.FindNpc(new NpcId(b.Person)) is { IsAlive: true } p
                         && ReturnNews.Sees(world, child, p)) is { } bond)
                KnowPerson(world, ctx, life, child, donor, bond);
        }
        ctx.ScheduleEvent(ctx.CurrentTick + CheckEveryHours, AfterlifeSystem.SystemName, AfterlifeSystem.Payload(AfterlifeSystem.Recall, id));
    }

    private static void KnowPlace(WorldState world, TickContext ctx, PastLifeEntry life, Npc child, Npc donor)
    {
        world.AfterlifeBook();
        life.PlaceKnown = true;
        Awaken(world, ctx, life, child);
        Remember(world, ctx, child, $"{child.Name} conhece este lugar de outra vida, a de {donor.Name}", donor.Id);
        Log(ctx, child, donor, -1, "lugar");
    }

    private static void KnowPerson(WorldState world, TickContext ctx, PastLifeEntry life, Npc child, Npc donor, KeptBond bond)
    {
        var rules = world.AfterlifeRulesNow;
        long now = ctx.CurrentTick;
        var other = world.FindNpc(new NpcId(bond.Person))!;
        world.AfterlifeBook();
        life.Kept = life.Kept with { Bonds = life.Kept.Bonds.Where(b => b.Person != bond.Person).ToList() };
        Awaken(world, ctx, life, child);

        // o que sobrou do vínculo desperta na criança, sem descer do que ela já sente por essa pessoa
        var felt = world.GetOrCreateRelationship(new RelationshipKey(child.Id, other.Id), now);
        felt.Shift(RelationshipAxis.Trust, Math.Max(0, bond.Trust - felt.Trust));
        felt.Shift(RelationshipAxis.Affection, Math.Max(0, bond.Affection - felt.Affection));
        felt.Shift(RelationshipAxis.Respect, Math.Max(0, bond.Respect - felt.Respect));
        felt.MarkContact(now);
        PsycheMechanic.Experience(world, child, LifeEventKind.PastLifeMet, other.Id.Value, now, 1, rules.RecallWelcomed);
        Remember(world, ctx, child, $"{child.Name} reconheceu {other.Name} de quando era {donor.Name}", other.Id);

        // quem amava o morto e é aberto ao que não entende acolhe; os outros estranham a criança
        double missed = Ties.Bond(world, other, donor);
        bool welcomes = (missed + other.Personality.Openness) / 2 >= rules.KeepBond;
        var back = world.GetOrCreateRelationship(new RelationshipKey(other.Id, child.Id), now);
        if (welcomes) back.Shift(RelationshipAxis.Affection, bond.Affection * missed / 100);
        else back.Shift(RelationshipAxis.Trust, -rules.TrustLost);
        back.MarkContact(now);
        PsycheMechanic.Experience(world, other, LifeEventKind.PastLifeMet, child.Id.Value, now,
            welcomes ? missed / 100 : Ties.Fearfulness(other), welcomes ? rules.RecallWelcomed : rules.RecallFeared);
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, $"{child.Name} disse a {other.Name} coisas que só {donor.Name} sabia",
            (welcomes ? rules.RecallWelcomed : rules.RecallFeared).Salience, now, [child.Id, donor.Id], other.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold);
        Log(ctx, child, donor, other.Id.Value, welcomes ? "acolheu" : "estranhou");
    }

    /// <summary>O primeiro reconhecimento traz as lembranças que sobraram: as contadas e as vividas (que pesam na decisão, AD-138).</summary>
    private static void Awaken(WorldState world, TickContext ctx, PastLifeEntry life, Npc child)
    {
        var kept = life.Kept;
        foreach (var memory in kept.Memories)
            if (memory.Importance > 0)
                world.AddNpcMemory(child.Id, MemoryCategory.Episodic, $"De outra vida: {memory.Content}", memory.Importance, ctx.CurrentTick, [child.Id],
                    child.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        foreach (var memory in kept.Lived)
            PsycheMechanic.Remember(world, child, memory.Kind, memory.Other, ctx.CurrentTick, memory.Salience);
        life.Kept = kept with { Memories = [], Lived = [] };
    }

    private static void Remember(WorldState world, TickContext ctx, Npc child, string text, NpcId about) =>
        world.AddNpcMemory(child.Id, MemoryCategory.Episodic, text, world.AfterlifeRulesNow.RecallWelcomed.Salience, ctx.CurrentTick, [about],
            child.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);

    private static void Log(TickContext ctx, Npc child, Npc donor, long person, string how) =>
        ctx.LogEvent(WorldEventKind.PastLifeRecalled, $"{child.Id.Value}|{donor.Id.Value}|{person}|{how}", sourceSystem: AfterlifeSystem.SystemName);
}
