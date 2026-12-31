using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1444: aprender com quem sabe mais. Só ensina quem tem o mesmo tipo de poder, está num nível acima e gosta de quem aprende; e só pede quem descobriu que
/// o outro tem poder (viu, ou mora com ele). Os moradores aprendem na convivência; quem o jogador conduz, só quando ele pede.</summary>
internal static class PowerLessons
{
    internal const string Learn = "learn-power", Teach = "teach-power";

    /// <summary>Sabe que <paramref name="other"/> tem poder: viu, ou mora com ele.</summary>
    internal static bool Aware(Npc npc, Npc other)
    {
        if (npc.Household is { } home && other.Household == home) return true;
        if (npc.Psyche?.Memories is not { } memories) return false;
        for (int i = 0; i < memories.Count; i++)
            if (memories[i].Kind == LifeEventKind.SawPower && memories[i].Other == other.Id.Value) return true;
        return false;
    }

    /// <summary>Os dois têm um poder do mesmo tipo (o mesmo, ou um que faz a mesma coisa).</summary>
    private static bool Alike(WorldState world, ExtraordinaryCarrierState a, ExtraordinaryCarrierState b)
    {
        foreach (var mine in PowerEffects.Powers(world, a))
            if (PowerMastery.Teaches(mine))
                foreach (var theirs in PowerEffects.Powers(world, b))
                    if (mine.Id == theirs.Id || mine.Effects.Any(e => theirs.Effects.Any(t => PowerCatalogData.Head(e) == PowerCatalogData.Head(t)))) return true;
        return false;
    }

    /// <summary><paramref name="teacher"/> sabe mais do mesmo tipo de poder, e o aluno já descansou da última lição.</summary>
    internal static bool Could(WorldState world, Npc teacher, Npc student) =>
        world.Extraordinary.Mastery is { } rules && teacher.IsAlive && student.IsAlive && teacher.Id != student.Id
        && world.CarrierOf(teacher.Id) is { IsManifested: true } knows && world.CarrierOf(student.Id) is { PowerIds.Count: > 0 } learns
        && PowerMastery.LevelOf(rules, knows.Runtime) > PowerMastery.LevelOf(rules, learns.Runtime)
        && !(learns.Runtime?.Path?.LessonTick is { } last && world.CurrentDate.TotalHours - last < rules.Lesson.RestHours) && Alike(world, learns, knows);

    /// <summary>Quem ensina quer?</summary>
    internal static bool Willing(WorldState world, Npc teacher, Npc student) =>
        world.Extraordinary.Mastery is { } rules && PossessionWill.CareFor(world, teacher, student) >= rules.Lesson.MinCare;

    internal static void Give(WorldState world, TickContext ctx, Npc teacher, Npc student)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.CarrierOf(student.Id) is not { } carrier) return;
        var runtime = PowerEnergy.Settled(world, carrier);
        PowerEnergy.Commit(world, student, carrier with { Runtime = runtime with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, rules.Lesson.Points) } });
        long taught = ctx.LogEvent(WorldEventKind.PowerTaught, $"{student.Id.Value}|{teacher.Id.Value}", PowerRealtimeSystem.SystemName);
        PowerMastery.Lived(world, ctx, student.Id, PowerMarks.Lesson, taught);
        PowerForms.Notice(world, student, PowerForms.Training);
        var bond = world.GetOrCreateRelationship(new RelationshipKey(student.Id, teacher.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
    }

    /// <summary>De hora em hora: o morador que ainda não chegou ao alto e está à toa ao lado de quem sabe mais aprende com ele, se o outro quiser.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Extraordinary.Mastery is not { } rules || npc.ControllerId is not null || npc.CurrentAction is not (ActionType.Idle or ActionType.Socialize)
            || world.CarrierOf(npc.Id) is not { Runtime: { Path: { } path } runtime }
            || path.LessonTick is { } last && ctx.CurrentTick - last < rules.Lesson.RestHours || PowerMastery.LevelOf(rules, runtime) + 1 >= rules.Levels.Count) return;
        Npc? best = null;
        foreach (var other in world.AliveNpcIndex.At(npc.CurrentLocation))
            if (other.ControllerId is null && other.CurrentAction is ActionType.Idle or ActionType.Socialize && (best is null || other.Id.Value < best.Id.Value) && world.CarrierOf(other.Id) is not null
                && Aware(npc, other) && Could(world, other, npc) && Willing(world, other, npc)) best = other;
        if (best is not null) Give(world, ctx, best, npc);
    }

    /// <summary>Quem o personagem sabe que poderia ensiná-lo, em ordem de id: só gente da cidade dele que ele viu usar poder ou que mora com ele.</summary>
    internal static List<Npc> Known(WorldState world, Npc npc) =>
        [.. world.LivingCarriers().Select(c => c.Npc).Where(o => o.City == npc.City && !o.IsAway && Aware(npc, o) && Could(world, o, npc)).OrderBy(o => o.Id.Value)];
}
