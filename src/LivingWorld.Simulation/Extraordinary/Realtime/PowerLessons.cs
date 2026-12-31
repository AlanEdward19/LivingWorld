using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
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

    /// <summary>Os poderes de <paramref name="student"/> em que <paramref name="teacher"/> sabe mais: o mesmo, ou um que faz a mesma coisa. Vazio enquanto o aluno
    /// descansa da última lição, seja de que poder for.</summary>
    internal static List<PowerDescriptor> Teachable(WorldState world, Npc teacher, Npc student)
    {
        var found = new List<PowerDescriptor>();
        if (world.Extraordinary.Mastery is not { } rules || !teacher.IsAlive || !student.IsAlive || teacher.Id == student.Id
            || world.CarrierOf(teacher.Id) is not { IsManifested: true } knows || world.CarrierOf(student.Id) is not { PowerIds.Count: > 0 } learns || Rests(world, rules, learns)
            || PlayerBody.Refusal(world, student, ActionType.UsePower) is not null || PlayerBody.Refusal(world, teacher, ActionType.UsePower) is not null) return found; // #220: pequeno demais para usar
        foreach (var mine in PowerEffects.Powers(world, learns))
        {
            if (!PowerMastery.Teaches(mine)) continue;
            int level = PowerMastery.LevelOf(world, learns, mine.Id);
            foreach (var theirs in PowerEffects.Powers(world, knows))
                if (PowerMastery.Teaches(theirs) && Alike(mine, theirs) && PowerMastery.LevelOf(world, knows, theirs.Id) > level) { found.Add(mine); break; }
        }
        return found;
    }

    /// <summary>O que o morador vai aprender sozinho: só enquanto a lição ainda o leva adiante; com os pontos prontos, falta viver, não ouvir.</summary>
    private static List<PowerDescriptor> Useful(WorldState world, PowerMasteryRules rules, ExtraordinaryCarrierState student, List<PowerDescriptor> powers)
    {
        powers.RemoveAll(p => PowerMastery.PathOf(student.Runtime, p.Id) is { Lessons: > 0 } path && path.Milli >= rules.Levels[PowerMastery.LevelOf(rules, path) + 1].From * 1000);
        return powers;
    }

    private static bool Alike(PowerDescriptor mine, PowerDescriptor theirs) =>
        mine.Id == theirs.Id || mine.Effects.Any(e => theirs.Effects.Any(t => PowerCatalogData.Head(e) == PowerCatalogData.Head(t)));

    private static bool Rests(WorldState world, PowerMasteryRules rules, ExtraordinaryCarrierState student)
    {
        if (student.Runtime?.Paths is not { } paths) return false;
        for (int i = 0; i < paths.Count; i++)
            if (paths[i].LessonTick is { } last && world.CurrentDate.TotalHours - last is >= 0 and var since && since < rules.Lesson.RestHours) return true; // o calendário de outro universo pode estar adiante
        return false;
    }

    /// <summary>O que falta aprender mais: o menor nível e, empatado, os menores pontos.</summary>
    private static PowerDescriptor Weakest(WorldState world, ExtraordinaryCarrierState carrier, List<PowerDescriptor> powers) =>
        powers.OrderBy(p => PowerMastery.LevelOf(world, carrier, p.Id)).ThenBy(p => PowerMastery.PathOf(carrier.Runtime, p.Id)?.Milli ?? 0).ThenBy(p => p.Id, StringComparer.Ordinal).First();

    internal static string NameOf(PowerDescriptor power) => power.Name ?? PowerCatalog.NameOf(power.Id);

    /// <summary>Quem ensina quer?</summary>
    internal static bool Willing(WorldState world, Npc teacher, Npc student) =>
        world.Extraordinary.Mastery is { } rules && PossessionWill.CareFor(world, teacher, student) >= rules.Lesson.MinCare;

    internal static void Give(WorldState world, TickContext ctx, Npc teacher, Npc student, string powerId)
    {
        if (world.Extraordinary.Mastery is not { } rules || world.CarrierOf(student.Id) is not { } carrier) return;
        var runtime = PowerEnergy.Settled(world, carrier);
        runtime = PowerMastery.Practiced(world, runtime with { MasteryMilli = PowerEnergy.Practice(runtime.MasteryMilli, rules.Lesson.Points) }, powerId, rules.Lesson.Points);
        PowerEnergy.Commit(world, student, carrier with { Runtime = runtime });
        long taught = ctx.LogEvent(WorldEventKind.PowerTaught, $"{student.Id.Value}|{teacher.Id.Value}|{powerId}", PowerRealtimeSystem.SystemName);
        PowerMastery.Lived(world, ctx, student.Id, powerId, PowerMarks.Lesson, taught);
        PowerForms.Notice(world, student, PowerForms.Training);
        var bond = world.GetOrCreateRelationship(new RelationshipKey(student.Id, teacher.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
    }

    /// <summary>De hora em hora: o morador que ainda não chegou ao alto e está à toa ao lado de quem sabe mais aprende com ele, se o outro quiser.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Extraordinary.Mastery is not { } rules || npc.ControllerId is not null || npc.CurrentAction is not (ActionType.Idle or ActionType.Socialize)
            || world.CarrierOf(npc.Id) is not { Runtime.Paths: { } paths } carrier || Rests(world, rules, carrier)) return;
        int lowest = int.MaxValue;
        for (int i = 0; i < paths.Count; i++) lowest = Math.Min(lowest, PowerMastery.LevelOf(rules, paths[i]));
        if (lowest + 1 >= rules.Levels.Count) return;
        foreach (var power in PowerEffects.Powers(world, carrier)) lowest = Math.Min(lowest, PowerMastery.LevelOf(world, carrier, power.Id)); // o que ele ainda nem começou a viver
        Npc? best = null; // só quem ele sabe que tem poder: a conta é pelos conhecidos dele, nunca pela multidão em volta
        if (npc.Household is { } home && world.FindHousehold(home) is { } house)
            for (int i = 0; i < house.Members.Count; i++) best = Better(world, rules, carrier, npc, lowest, best, house.Members[i].Value);
        if (npc.Psyche?.Memories is { } memories)
            for (int i = 0; i < memories.Count; i++)
                if (memories[i].Kind == LifeEventKind.SawPower && memories[i].Other is { } seen) best = Better(world, rules, carrier, npc, lowest, best, seen);
        if (best is not null) Give(world, ctx, best, npc, Weakest(world, carrier, Useful(world, rules, carrier, Teachable(world, best, npc))).Id);
    }

    /// <summary>De dois que podem ensinar agora, o de menor id: o de antes, ou <paramref name="id"/>, se está ao lado, à toa, sabe mais e quer.</summary>
    private static Npc? Better(WorldState world, PowerMasteryRules rules, ExtraordinaryCarrierState student, Npc npc, int lowest, Npc? best, long id) =>
        best is not null && id >= best.Id.Value || world.FindNpc(new NpcId(id)) is not { IsAlive: true, ControllerId: null } other || other.CurrentAction is not (ActionType.Idle or ActionType.Socialize)
        || world.CarrierOf(other.Id) is not { } knows || !AnyAbove(world, rules, knows, lowest) || !Beside(world, npc, other) || !Willing(world, other, npc)
        || Useful(world, rules, student, Teachable(world, other, npc)).Count == 0 ? best : other;

    private static bool Beside(WorldState world, Npc npc, Npc other)
    {
        var here = world.AliveNpcIndex.At(npc.CurrentLocation);
        for (int i = 0; i < here.Count; i++)
            if (ReferenceEquals(here[i], other)) return true;
        return false;
    }

    private static bool AnyAbove(WorldState world, PowerMasteryRules rules, ExtraordinaryCarrierState carrier, int level)
    {
        foreach (var power in PowerEffects.Powers(world, carrier))
            if (PowerMastery.LevelOf(rules, PowerMastery.PathOf(carrier.Runtime, power.Id)) > level) return true;
        return false;
    }

    /// <summary>Quem o personagem sabe que poderia ensiná-lo, em ordem de id, e em que poderes: só gente da cidade dele que ele viu usar poder ou que mora com ele.</summary>
    internal static List<(Npc Teacher, List<PowerDescriptor> Powers)> Known(WorldState world, Npc npc) =>
        [.. world.LivingCarriers().Select(c => c.Npc).Where(o => o.City == npc.City && !o.IsAway && Aware(npc, o)).OrderBy(o => o.Id.Value)
            .Select(o => (o, Teachable(world, o, npc))).Where(t => t.Item2.Count > 0)];
}
