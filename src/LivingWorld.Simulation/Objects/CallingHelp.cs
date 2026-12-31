using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320 ("chama ajuda", dado <c>Symptoms.help</c>): quem está muito mal ou desmaiou não fica sozinho. Quem está no mesmo prédio, acordado e livre — o morador, o vizinho em visita — vai até
/// o lado e fica um pouco (a tarefa <c>aid</c> do desmaio); sendo grave (desmaiou de novo, ou um sintoma no alto), liga para o posto de saúde (#321) e o doente vai à consulta no horário do posto.
/// O corpo do jogador é acudido pela mesma regra; com ordem dele em curso não é puxado para acudir (vê o aviso e decide), e vai ao posto por conta própria.</summary>
public static class CallingHelp
{
    /// <summary>Pode largar o que faz para acudir agora: vivo, acordado, livre (não caído nem acudindo), no mapa; a visita também (o vizinho que está na casa).</summary>
    internal static bool CanHelp(WorldState world, Npc npc) =>
        npc.IsAlive && !Fainting.Holds(npc) && npc.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, npc)
        && (npc.ControllerId is null || CriticalNeeds.FreeBody(world, npc)); // a ordem do jogador vence: ele vê o aviso e decide

    /// <summary>#487: a saúde no limite (<see cref="AliveNpcIndex.EndangeredHealth"/>), o mesmo perigo que a percepção vê.</summary>
    internal static bool Endangered(Npc npc) => npc.Health <= AliveNpcIndex.EndangeredHealth;

    /// <summary>O sintoma mais forte que a pessoa sente agora (0–100).</summary>
    public static double Worst(WorldState world, SymptomRules rules, Npc npc, long ms)
    {
        double most = 0;
        foreach (var def in rules.Defs) most = Math.Max(most, BodySymptoms.Intensity(world, rules, npc, def.Id, ms));
        return most;
    }

    /// <summary><paramref name="helper"/> larga o que fazia, vai para o lado de <paramref name="patient"/> e fica (<c>aid</c>) até <paramref name="untilMs"/>.</summary>
    internal static void Come(WorldState world, TickContext ctx, Npc helper, Npc patient, long now, long untilMs)
    {
        Fainting.Drop(world, ctx, helper, now);
        SocialInteractions.PlaceBeside(world, helper, patient);
        helper.SetBodyTask(new BodyTask(Fainting.AidAction, now, untilMs) { Partner = patient.Id.Value });
        helper.Step(untilMs, 0, now);
        ctx.ScheduleEventAtMs(untilMs, BodyTaskSystem.SystemName, $"{helper.Id.Value}|{now}|fh");
    }

    /// <summary>De hora em hora, para quem sente: a ligação ao posto que espera o horário; e, muito mal, quem está perto vem ver como ele está (no máximo uma vez a cada <c>everyH</c>).</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, long ms)
    {
        if (rules.Help is not { } help || !npc.IsAlive || Fainting.Holds(npc)) return;
        var state = npc.Symptoms ?? SymptomState.Empty;
        double worst = Endangered(npc) ? 100 : Worst(world, rules, npc, ms); // #487: a saúde no limite (o perigo que a percepção vê) é o pior mal que se vê: quem está no prédio vem ver e liga para o posto
        if (state.CallMs > 0)
        {
            bool serious = worst >= help.UnwellAbove || state.Faints.Count > 0;
            if (!serious || Illness.UnderCare(world, npc, state, ms) || Illness.SeeDoctor(world, ctx, npc, ms)) npc.SetSymptoms((npc.Symptoms ?? SymptomState.Empty) with { CallMs = 0 }); // melhorou, ou foi à consulta
            state = npc.Symptoms ?? SymptomState.Empty;
        }

        if (worst < help.UnwellAbove || state.HelpedMs > 0 && ms - state.HelpedMs < help.EveryH * WorldMillis.PerHour) return;
        if (Helper(world, rules, help, npc, ms) is not { } helper) return;
        if (!Groceries.FetchesFor(world, ctx, helper, npc, ms)) Come(world, ctx, helper, npc, ms, ms + help.CheckMin * 60_000L);
        npc.SetSymptoms((npc.Symptoms ?? SymptomState.Empty) with { HelpedMs = ms });
        Tell(world, npc, helper, ms, "help-checked", help.Texts?.GetValueOrDefault("checked"));
        if (worst >= help.CallAbove && state.CallMs == 0 && !Illness.UnderCare(world, npc, state, ms)) Call(world, ctx, helper, npc, ms); // #487: com a ligação ainda esperando o posto, quem vem ver não liga de novo (a cada visita o diário repetia a ligação)
    }

    /// <summary>Quem vem ver: no mesmo prédio (qualquer andar), pode acudir e não está mal ele mesmo; o da casa antes da visita, depois pelo id.</summary>
    private static Npc? Helper(WorldState world, SymptomRules rules, HelpRules help, Npc patient, long ms)
    {
        if (PlayerGround.InsideBuilding(world, patient) is not { } building) return null;
        Npc? best = null;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == patient.Id || !CanHelp(world, other) || PlayerGround.InsideBuilding(world, other) != building) continue;
            if (Endangered(other) || other.ExtraNeeds is not null && Worst(world, rules, other, ms) >= help.UnwellAbove) continue; // #487: quem está no limite não acode
            if (best is null || Better(other, best, patient)) best = other;
        }

        return best;
    }

    private static bool Better(Npc a, Npc b, Npc patient)
    {
        bool homeA = a.Household == patient.Household, homeB = b.Household == patient.Household;
        return homeA != homeB ? homeA : a.Id.Value < b.Id.Value;
    }

    /// <summary>O fim do desmaio: grave (desmaiou de novo no prazo, ou ainda passa da linha do desmaio, ou um sintoma ≥ <c>callAbove</c>), quem acudiu liga para o posto; sozinho, ele mesmo liga.</summary>
    internal static void AfterFaint(WorldState world, TickContext ctx, Npc patient, long now)
    {
        if (BodySymptoms.RulesOf(world) is not { Help: { } help, Faint: { } faint } rules) return;
        bool again = patient.Symptoms is { } s && s.Faints.Count >= faint.RepeatCount;
        if (!again && Fainting.Score(world, patient, now) <= faint.Above && Worst(world, rules, patient, now) < help.CallAbove) return;
        Npc by = patient;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.BodyTask is { Action: Fainting.AidAction } task && task.Partner == patient.Id.Value && (by == patient || other.Id.Value < by.Id.Value)) by = other;
        Call(world, ctx, by, patient, now);
    }

    /// <summary>A ligação ao posto: o aviso, e o doente vai à consulta agora se o posto atende; senão, espera o horário (de hora em hora) — o aviso diz que está fechado.</summary>
    internal static void Call(WorldState world, TickContext ctx, Npc by, Npc patient, long now)
    {
        var help = BodySymptoms.RulesOf(world)?.Help;
        Tell(world, patient, by, now, "help-called", help?.Texts?.GetValueOrDefault("called"));
        if (Illness.SeeDoctor(world, ctx, patient, now)) return;
        patient.SetSymptoms((patient.Symptoms ?? SymptomState.Empty) with { CallMs = now });
        Tell(world, patient, by, now, "help-closed", help?.Texts?.GetValueOrDefault("closed"));
    }

    private static void Tell(WorldState world, Npc npc, Npc by, long now, string kind, string? text)
    {
        if (text is null || CareerWork.CatalogOf(world) is not { } catalog) return;
        world.CareersLedger().Notify(now, npc.Id.Value, npc.Household?.Value ?? 0, kind, text.Replace("{who}", npc.GivenName).Replace("{by}", by.GivenName), 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
