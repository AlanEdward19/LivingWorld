using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o círculo que usa o proibido: chama adulto ambicioso que pouco se importa com os outros, ensina a ele o que o conselho veda, e ataca adulto que está à mão.</summary>
internal static class StudyCircles
{
    private const int AdultYears = 18, StartSkill = 300, Covets = 80; // quem chefia o círculo quer a arma que não perde

    internal static bool Bent(Npc npc) => npc.Personality.Ambition >= 60 && npc.Personality.Altruism <= 45;

    /// <summary>Uma vez por mês: um por vez, quem serve pode entrar. O orgulho da família antiga e a mágoa pesam a favor.</summary>
    internal static void Gather(WorldState world, TickContext ctx, StudySociety society, List<Npc> folk)
    {
        if (society.Circle is not { } circle || society.Council is not { } council || StudySocietyLife.Day(world, ctx) % world.Calendar.DaysPerMonth != 0) return;
        var members = folk.FindAll(n => StudyPeople.Of(world, n.Id)?.Circle == true);
        if (members.Count >= circle.Most) return;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < Math.Max(AdultYears, circle.FromAgeYears) || !Bent(npc) || StudyPeople.Of(world, npc.Id) is not { Circle: false } || world.IsHeld(npc.Id)) continue;
            int chance = circle.JoinPm * (StudyFamilies.Proud(world, npc) ? 2 : 1) * (StudyFigures.Of(world, Who.Lord) is null ? 1 : 2); // com quem os chefie, mais gente vem
            if (ctx.OneShot($"study-circle-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1000 >= chance) continue;
            Join(world, ctx, council, npc, StudyFigures.Of(world, Who.Lord) ?? members.OrderByDescending(m => StudyPeople.Of(world, m.Id)!.Taint).ThenBy(m => m.Id.Value).FirstOrDefault());
            return;
        }
    }

    internal static void Join(WorldState world, TickContext ctx, StudyCouncil council, Npc npc, Npc? leader)
    {
        var page = StudyPeople.Edit(world, npc.Id);
        page.Circle = true;
        foreach (string power in council.Forbidden)
        {
            if (!StudyPeople.Has(world, npc.Id, power)) ExtraordinaryStateSystem.Acquire(world, ctx, npc, power, "circle", null, seen: false);
            page.Skill[power] = Math.Max(page.Skill.GetValueOrDefault(power), StartSkill);
        }
        ctx.LogEvent(WorldEventKind.PowerCircleJoined, $"{npc.Id.Value}|{leader?.Id.Value ?? -1}", StudySystem.SystemName);
    }

    /// <summary>De hora em hora: quem é do círculo, está acordado e tem alguém à mão (quem o magoou, quem não é de família antiga, quem é de fora) pode atacar. Nunca menor de idade.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, List<Npc> folk)
    {
        if (society.Circle is not { DeedPm: > 0 } circle || society.Council is not { } council) return;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || StudyPeople.Of(world, npc.Id) is not { Circle: true } || npc.CurrentAction == ActionType.Sleep || !npc.IsAlive || world.IsHeld(npc.Id)
                || ctx.OneShot($"study-deed-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1000 >= circle.DeedPm) continue;
            var at = PlayerGround.PoseOf(world, npc);
            var target = PowerWitness.Around(world, at, 8).Where(n => n.IsAlive && n.Id != npc.Id && n.Household != npc.Household && n.AgeYears(world.CurrentDate) >= AdultYears && StudyPeople.Of(world, n.Id)?.Circle != true && !SpellDark.Veiled(world, n))
                .DistinctBy(n => n.Id.Value).Select(n => (Npc: n, Score: Hate(world, npc, n))).Where(t => t.Score > 0).OrderByDescending(t => t.Score).ThenBy(t => t.Npc.Id.Value).FirstOrDefault().Npc;
            if (target is null) continue;
            foreach (string power in council.Forbidden) // na ordem do dado: do mais brando ao pior
                if (Dares(world, npc, target, power) && PowerCommands.UseRefusal(world, ctx, npc, power) is null && PowerCommands.Use(world, ctx, npc, power, target.Id, null) is { IsSuccess: true, Value: { } done }
                    && (done.Applied || done.Reason?.StartsWith("resolution:", StringComparison.Ordinal) == true)) break;
        }
    }

    private static int Hate(WorldState world, Npc npc, Npc other) =>
        (world.Crime?.GrudgeOf(npc.Id.Value, other.Id.Value)?.Intensity ?? 0) * 2 + (StudyPeople.Of(world, other.Id) is { Kin: StudyFamilies.Mixed or StudyFamilies.First } ? 20 : 0)
        + (StudyPeople.Rules(world) is { } rules && !StudyPeople.Knows(world, rules, other) ? 10 : 0)
        + (StudyFigures.Is(world, npc, Who.Lord) && StudyLegends.Help(world, other.Id) > 0 ? Covets : 0);

    /// <summary>O que mata de um golpe, só contra quem ele odeia.</summary>
    private static bool Dares(WorldState world, Npc npc, Npc target, string power) =>
        PowerEffects.Find(world, power) is { } rule && (rule.Effects.All(e => !PowerShots.TryRead(e, out var shot) || shot.Damage < target.Health) || Hate(world, npc, target) >= 80);
}
