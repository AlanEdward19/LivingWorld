using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o conselho que governa o povo: quem é visto lançando o proibido é acusado, julgado na hora marcada e preso, pela mesma custódia da cidade.</summary>
internal static class StudyCouncils
{
    /// <summary>A pena do conselho não tem caso na justiça da cidade.</summary>
    private const long CouncilCase = -1;

    internal static bool Forbidden(StudySociety? society, string power) => society?.Council?.Forbidden.Contains(power, StringComparer.Ordinal) == true;

    /// <summary>Lançou o proibido: fica a marca nele, e quem é do povo e viu (ou sofreu e viveu) o acusa.</summary>
    internal static void Cast(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc, string power)
    {
        if (!Forbidden(rules.Society, power)) return;
        StudyPeople.Edit(world, npc.Id).Taint++;
        int seers = PowerWitness.Watching(world, npc).Count(n => StudyPeople.Knows(world, rules, n) && StudyPeople.Of(world, n.Id)?.Circle != true);
        if (seers == 0) return;
        Accuse(world, ctx, rules.Society!.Council!, npc, power, seers);
    }

    internal static void Accuse(WorldState world, TickContext ctx, StudyCouncil council, Npc npc, string power, int seers)
    {
        var charges = StudySocietyLife.Commons(world).Charges;
        if (charges.Find(c => c.Accused == npc.Id.Value) is { } known) { known.Seers += seers; return; }
        charges.Add(new StudyCharge { Accused = npc.Id.Value, Power = power, Seers = seers, Tick = ctx.CurrentTick });
        StudySocietyLife.Notify(world, npc, $"Viram você lançar o que {council.Name} proíbe. Você será julgado às {council.TrialHour} h.");
    }

    /// <summary>Uma testemunha só pode não bastar; várias quase sempre bastam. A pena cresce com o que ele já fez.</summary>
    internal static void Judge(WorldState world, TickContext ctx, StudyCouncil council)
    {
        Free(world, ctx);
        if (world.PowerStudy!.Commons is not { Charges.Count: > 0 } commons) return;
        foreach (var charge in commons.Charges.ToList())
        {
            var npc = world.FindNpc(new NpcId(charge.Accused));
            var served = npc is null ? null : world.Crime?.Court?.CustodyOf(npc.Id.Value);
            // está longe, sequestrado ou à espera da corte da cidade: a acusação espera por ele; só a morte a encerra
            if (npc is { IsAlive: true } && (npc.IsAway || world.Crime?.CaptivityOf(npc.Id.Value) is not null || served is { Kind: not CustodyKind.Sentence })) continue;
            commons.Charges.Remove(charge);
            world.TouchPowerStudy();
            if (npc is not { IsAlive: true }) continue;
            double doubt = 1;
            for (int i = 0; i < Math.Min(charge.Seers, 8); i++) doubt *= 0.35;
            bool guilty = world.CrimeOn && ctx.OneShot($"study-trial-{charge.Accused}-{charge.Tick}").NextDouble() >= doubt;
            var page = StudyPeople.Edit(world, npc.Id);
            int days = guilty ? council.JailDays * Math.Clamp(page.Taint, 1, 5) : 0;
            ctx.LogEvent(WorldEventKind.PowerTrialHeld, $"{npc.Id.Value}|{charge.Power}|{charge.Seers}|{days}", StudySystem.SystemName);
            string spell = PowerEffects.Find(world, charge.Power)?.Name ?? charge.Power;
            StudySocietyLife.Tell(world, ctx, guilty ? $"{council.Name} condenou {npc.Name} a {days} dias em {council.PrisonName}, por {spell}." : $"{council.Name} absolveu {npc.Name}, acusado de {spell}: faltou prova.", npc);
            if (!guilty) { StudySocietyLife.Notify(world, npc, $"{council.Name} não achou prova bastante, e você foi solto."); continue; }
            StudySchools.Score(world, page, -20);
            PowerMobility.Land(world, ctx, npc);
            long until = ctx.CurrentTick + (long)days * world.Calendar.HoursPerDay;
            if (served is null) CourtCustody.Put(world, npc, CustodyKind.Sentence, CouncilCase, Cell(world, council, npc), until, ctx.CurrentTick);
            else if (served.UntilTick is { } end) served.UntilTick = Math.Max(end, until); // já cumpre uma pena: fica onde está e vale a maior
            LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc);
            PsycheMechanic.Experience(world, npc, LifeEventKind.Punished, -1, ctx.CurrentTick);
            StudySocietyLife.Notify(world, npc, $"{council.Name} condenou você a {days} dias em {council.PrisonName}.");
        }
    }

    /// <summary>Quem cumpriu sai. O conselho solta os seus: nem todo mundo tem a corte da cidade, que solta os dela.</summary>
    private static void Free(WorldState world, TickContext ctx)
    {
        if (world.Crime?.Court is not { } court) return;
        foreach (var held in court.Custody.FindAll(c => c.Kind == CustodyKind.Sentence && c.CaseId == CouncilCase && ctx.CurrentTick >= c.UntilTick)) CourtCustody.Release(world, ctx, held, "cumpriu");
    }

    private static CellCoord Cell(WorldState world, StudyCouncil council, Npc npc) =>
        StudyLessons.PlaceOf(world, council.Prison, npc) ?? npc.CurrentLocation;
}
