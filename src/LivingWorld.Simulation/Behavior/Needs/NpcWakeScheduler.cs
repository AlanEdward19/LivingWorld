using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>Agenda acordar NPC no tick em que a ação termina ou uma necessidade cruza limiar.
/// Também agenda wakes event-driven via
/// <see cref="AttentionRouter"/>.</summary>
public static class NpcWakeScheduler
{
    /// <summary>Nome do sistema dos despertares quando eram eventos do <see cref="EventScheduler"/>: só a leitura de
    /// snapshot antigo ainda o procura em <c>PendingEvents</c> (AD-129).</summary>
    public const string SystemName = "npc-wake";

    /// <summary>Monta o lote de quem acorda neste tick (instante <paramref name="nowMs"/>) a partir da fila de despertar do
    /// mundo (AD-129, ADR-0050).</summary>
    public static void PrepareWakeBatch(WorldState world, long nowMs) => world.PrepareNpcWakeBatch(nowMs);

    /// <summary><paramref name="ctx"/> fica na assinatura por simetria com os outros agendamentos do tick; a fila de
    /// despertar é do <see cref="WorldState"/> e não passa pelo <see cref="EventScheduler"/>.</summary>
    public static void ScheduleWake(WorldState world, TickContext ctx, long npcId, long targetTick)
    {
        _ = ctx;
        world.ReplaceNpcWake(npcId, targetTick);
    }

    /// <summary>Agenda wake imediato (próximo tick) para NPCs roteados pelo AttentionRouter
    /// que tenham Intent Active — dedupe via <see cref="WorldState.ReplaceNpcWake"/>.</summary>
    public static void ScheduleAttentionWakes(
        WorldState world, TickContext ctx, WorldEvent evt, AttentionRules rules, long now)
    {
        var routed = AttentionRouter.RouteRelevantNpcs(world, evt, rules);
        foreach (var npcId in routed.OrderBy(id => id.Value))
        {
            if (world.FindNpc(npcId) is not { IsAlive: true } npc) continue;
            // sem Intent válido, comportamento antigo (só threshold/fim de ação).
            if (npc.IntentStatus != IntentStatus.Active) continue;

            long wakeAt = ComputeNextWakeTick(
                npc, world.NeedsRules, world.ActionCatalog, now, world,
                eventDrivenWakeTick: now + 1);
            ScheduleWake(world, ctx, npcId.Value, wakeAt);
        }
    }

    public static long ComputeNextWakeTick(
        Npc npc, NeedsRules needsRules, ActionCatalog catalog, long now, WorldState world,
        long? eventDrivenWakeTick = null, long? travelArrivalTick = null, LifeStage? lifeStage = null)
    {
        long next = long.MaxValue;
        var cause = WakeCause.Fallback;
        // Comer, comprar (ou ir comprar) atendem fome e sede; dormir (ou ir para a cama) atende o sono.
        var current = npc.CurrentAction;
        var purpose = current == ActionType.Travel ? npc.TravelPurpose : current;
        bool feeding = purpose is ActionType.Eat or ActionType.Buy;
        bool resting = purpose == ActionType.Sleep;
        // AD-187: a caminho da água (ida de água em curso, ida ou volta) e sem nada nas mãos, a decisão da hora só manda seguir, salvo a
        // fome à beira da morte: a necessidade já urgente não reacorda de hora em hora (despertar sem efeito); acorda na chegada, no
        // cruzamento que ainda vem e quando a fome chega ao ponto que mudaria a escolha. Quem leva algo acorda como antes (come do que
        // leva, devolve à despensa perto de casa)
        bool waterBound = current == ActionType.Travel && (LivingWorld.Simulation.Economy.Supply.WaterFetch.OnTheWay(world, npc)
                || LivingWorld.Simulation.Population.Presence.Encounters.OnTheWay(world, npc)) // #68: a ida ao encontro é igual
            && world.Invention is { } carry && !carry.CarriesOrHolds(npc.Id.Value);
        bool freightBound = !waterBound && LivingWorld.Simulation.Economy.Supply.Freight.OnTheWay(world, npc); // #179: o frete também segue até chegar
        waterBound |= freightBound;
        Consider(ref next, ref cause, NextNeedWake(npc.HungerNeed, now, needsRules.UrgencyThreshold, servedByCurrentAction: feeding || waterBound), WakeCause.NeedCrossing);
        if (waterBound)
            Consider(ref next, ref cause, NextThresholdCrossing(npc.HungerNeed, now, LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit), WakeCause.NeedCrossing);
        if (freightBound)
            Consider(ref next, ref cause, NextThresholdCrossing(npc.ThirstNeed, now, LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit), WakeCause.NeedCrossing);
        Consider(ref next, ref cause, NextNeedWake(npc.ThirstNeed, now, needsRules.UrgencyThreshold, servedByCurrentAction: feeding || waterBound), WakeCause.NeedCrossing);
        Consider(ref next, ref cause, NextNeedWake(npc.SleepNeed, now, needsRules.UrgencyThreshold, servedByCurrentAction: resting || waterBound), WakeCause.NeedCrossing);
        Consider(ref next, ref cause, waterBound ? NextNeedWake(npc.SocialNeed, now, needsRules.UrgencyThreshold, servedByCurrentAction: true)
            : NextSocialWake(npc.SocialNeed, now, needsRules.UrgencyThreshold, busy: current is ActionType.Work or ActionType.Sleep || SelfCare.TooYoungToSeekCompany(world, npc)), WakeCause.NeedCrossing);

        if (npc.ExtraNeeds is not null || npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action or LivingWorld.Simulation.Objects.SocialInteractions.Action } || world.ObjectCatalog?.Social is not null) // #255: o fim do uso e o cruzamento das necessidades do catálogo
            Consider(ref next, ref cause, WorldMillis.ToHourCeiling(LivingWorld.Simulation.Objects.HomeLife.NextWakeMs(world, npc, WorldMillis.FromHours(now))), WakeCause.NeedCrossing);

        // Viagem com chegada conhecida termina na chegada, não na duração máxima de Travel: depois dessa duração o
        // "fim de ação" já vencido acordava o viajante de hora em hora até chegar, sem nada para concluir (#152).
        bool arrivalPending = travelArrivalTick is { } pendingArrival && pendingArrival > now;
        if (npc.CurrentAction is { } action && !arrivalPending)
        {
            long actionEnd = npc.ActionStartedAtTick + LivingWorld.Simulation.Objects.ObjectUse.DurationHours(world, npc, action, catalog);
            Consider(ref next, ref cause, actionEnd, WakeCause.ActionEnd);
        }
        if (npc.SleepRecoverPerHour > 0 && LivingWorld.Simulation.Objects.ObjectUse.RestedAtMs(world, npc, WorldMillis.FromHours(now)) is var restedMs && restedMs != long.MaxValue)
            Consider(ref next, ref cause, WorldMillis.ToHourCeiling(restedMs), WakeCause.ActionEnd); // playtest 7: acorda descansado

        // AD-187: a virada da rotina também não muda a ida de água (vem antes de tudo que não é urgente)
        if (!waterBound) Consider(ref next, ref cause, NextRoutineBoundaryWake(npc, catalog, now, world, lifeStage), WakeCause.RoutineBoundary);

        // Quem está a caminho acorda ao chegar, não ao fim da duração máxima da ação: sem isso toda viagem
        // de 1–2 h só terminava às 4 h, e o trajeto comia o dia.
        if (travelArrivalTick is { } arrival)
            Consider(ref next, ref cause, arrival, WakeCause.TravelArrival);

        if (eventDrivenWakeTick is { } attentionTick)
            Consider(ref next, ref cause, attentionTick, WakeCause.Attention);
        // #398: quem espera sem ninguém ao alcance no lugar de ver gente acorda na hora da desistência (e volta para casa)
        long outing = long.MaxValue; // #410: a desistência e o fim da estada no largo, instantes marcados que o despertar atrasado não pode passar
        if (LivingWorld.Simulation.Objects.SocialOuting.GiveUpDueMs(world, npc) is { } giveUpMs)
            outing = Math.Max(now + 1, WorldMillis.ToHourCeiling(giveUpMs));
        if (world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.DueMs(world, npc) is { } stayMs) // #297: o fim da estada no largo
            outing = Math.Min(outing, Math.Max(now + 1, WorldMillis.ToHourCeiling(stayMs)));
        Consider(ref next, ref cause, outing, WakeCause.Attention);

        if (next == long.MaxValue) next = now + 1;
        if (next <= now)
        {
            next = now + 1;
            cause = cause == WakeCause.NeedCrossing ? WakeCause.NeedAlreadyUrgent : WakeCause.Overdue;
        }
        world.WakeCounters.RecordScheduled(npc.Id.Value, cause, npc.CurrentAction);

        double reaction = AttributeMechanic.ReactionSpeedMultiplier(world, npc);
        if (reaction > 1)
        {
            long span = next - now;
            next = now + Math.Max(1L, (long)Math.Ceiling(span / reaction));
        }

        return next;
    }

    /// <summary>Mesmo resultado de <c>Math.Min</c> em cadeia, guardando quem deu o mínimo (empate: o primeiro).</summary>
    private static void Consider(ref long next, ref WakeCause cause, long candidate, WakeCause candidateCause)
    {
        if (candidate >= next) return;
        next = candidate;
        cause = candidateCause;
    }

    /// <summary>Próxima fronteira da rotina (troca de ação), menos o tempo de deslocamento quando a nova
    /// ação é ir trabalhar ou dormir em outro lugar: quem sai de casa para chegar às 6 h acorda a tempo.</summary>
    private static long NextRoutineBoundaryWake(
        Npc npc, ActionCatalog catalog, long now, WorldState world, LifeStage? knownStage)
    {
        var date = world.CurrentDate;
        var stage = knownStage ?? world.LifeStageRules.LifeStageOf(npc.AgeYears(date));
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        long hour = date.TotalHours;

        // #285: o horário do cargo no local é a rotina (sem cargo no local, a tabela de sempre)
        var (untilChange, upcoming) = LivingWorld.Simulation.Careers.CareerRoutine.NextChange(world, npc, catalog, profession, stage, hour);
        // Quem já está a caminho da próxima ação da rotina não precisa sair mais cedo de novo: sem isto, um trajeto
        // maior que o tempo até a fronteira acordava o NPC a cada hora só para confirmar a mesma viagem (#152).
        // #469 (AD-346): quem já faz o que a rotina vai pedir (dorme antes da hora de dormir, está à toa antes da folga) não acorda na
        // virada: 9 em cada 10 desses despertares não mudavam nada; o fim da ação em curso acorda e decide já na faixa nova
        if (npc.CurrentAction == upcoming) return long.MaxValue;
        // #189, #167: quem hoje não vai ao trabalho (na mata, ou o frio o segura) e está à toa segue à toa na hora do turno: a mesma regra acima
        if (npc.CurrentAction == ActionType.Idle && upcoming == ActionType.Work && hour / world.Calendar.HoursPerDay is var today
            && (hour + untilChange) / world.Calendar.HoursPerDay == today && LivingWorld.Simulation.Hearth.HearthNow.KeptFromWork(world, npc, today)) return long.MaxValue;
        bool alreadyHeadingThere = npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == upcoming;
        long lead = alreadyHeadingThere ? 0 : BehaviorDecisionSystem.CommuteLeadHours(world, npc, upcoming);
        return now + Math.Max(1, untilChange - lead);
    }

    /// <summary>#594: ao passar de hora em hora para o passo fino (o jogador entra no mundo, a velocidade volta a 1×) os despertares
    /// agendados ainda estão na hora cheia e a vila ficava parada até a próxima virada. Quem não está a caminho e tem a rua perto de casa
    /// ou a troca da rotina antes disso acorda nela. Só adianta (o mínimo com o despertar guardado): no passo fino seguido não muda nada.
    /// O relógio chama no primeiro tick fino (o Δ é entrada: a mesma sequência de Δ dá o mesmo mundo).</summary>
    public static void CatchUpOnFineEntry(WorldState world)
    {
        if (!world.FineTime || world.ActionCatalog.Rhythm is null) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var catalog = world.ActionCatalog;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.CurrentAction == ActionType.Travel || world.PendingWakeMsOf(npc.Id.Value) is not { } pending || pending <= nowMs) continue;
            long due = BehaviorDecisionSystem.OutdoorsWakeMs(world, npc, nowMs, entry: true);
            due = Math.Min(due, RoutineBoundaryWakeMs(npc, catalog, nowMs, world, null));
            if (due > nowMs && due < pending) world.ReplaceNpcWakeAtMs(npc.Id.Value, due);
        }
    }

    /// <summary>#594 (AD-403): <see cref="NextRoutineBoundaryWake"/> no passo fino: o instante da troca (o minuto do plano no ritmo pessoal, a hora cheia na tabela e no cargo no local, #409), menos
    /// o caminho real (ms) quando a ação nova é trabalho ou cama noutro lugar. Antes a troca caía na hora cheia e a ida contava em horas
    /// inteiras: todo mundo acordava, saía e voltava nos primeiros minutos da hora.</summary>
    internal static long RoutineBoundaryWakeMs(Npc npc, ActionCatalog catalog, long nowMs, WorldState world, LifeStage? knownStage)
    {
        var stage = knownStage ?? world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        var (changeMs, upcoming) = LivingWorld.Simulation.Careers.CareerRoutine.NextChangeMs(world, npc, catalog, profession, stage, nowMs);
        if (changeMs == long.MaxValue) return long.MaxValue;
        bool alreadyHeadingThere = npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == upcoming;
        long lead = alreadyHeadingThere ? 0 : BehaviorDecisionSystem.CommuteLeadMs(world, npc, upcoming);
        long due = changeMs - lead;
        return due > nowMs ? due : changeMs; // a saída já venceu (a decisão de agora a viu): o próximo olhar é a própria troca, nunca um despertar a cada tick
    }

    public static void RescheduleAfterHour(
        WorldState world, TickContext ctx, Npc npc, NeedsRules needsRules, ActionCatalog catalog, long now,
        long? travelArrivalTick = null, LifeStage? lifeStage = null, long? lookAgainTick = null)
    {
        if (world.FineTime)
        {
            // AD-197c: a chegada e o fim da ação caem no instante certo (a fase da hora em que a viagem saiu)
            long? arrivalMs = travelArrivalTick is { } arrival ? arrival * WorldMillis.PerHour + npc.ActionPhaseMs : null;
            RescheduleAtMs(world, npc, needsRules, catalog, arrivalMs, lifeStage);
            return;
        }
        ScheduleWake(world, ctx, npc.Id.Value, ComputeNextWakeTick(
            npc, needsRules, catalog, now, world, eventDrivenWakeTick: lookAgainTick, travelArrivalTick: travelArrivalTick, lifeStage: lifeStage)); // #353: o olhar de novo no lugar de ver gente
    }

    /// <summary>AD-197h: reagenda no passo fino com a chegada já em ms (<c>TravelArrivalMs</c>).</summary>
    public static void RescheduleAtMs(WorldState world, Npc npc, NeedsRules needsRules, ActionCatalog catalog, long? travelArrivalMs,
        LifeStage? lifeStage = null) =>
        world.ReplaceNpcWakeAtMs(npc.Id.Value,
            ComputeNextWakeMs(npc, needsRules, catalog, world.CurrentDate.TotalMilliseconds, world, travelArrivalMs, lifeStage));

    /// <summary>AD-197c: o mesmo despertar de <see cref="ComputeNextWakeTick"/> no passo fino, em milissegundos: fim de ação e
    /// chegada no instante exato (com a fase da hora em que começaram), necessidade no instante em que cruza o limiar, virada da
    /// rotina na hora cheia do calendário. Atrasado ou sem candidato, uma hora depois (a cadência de antes).</summary>
    public static long ComputeNextWakeMs(
        Npc npc, NeedsRules needsRules, ActionCatalog catalog, long nowMs, WorldState world, long? travelArrivalMs = null,
        LifeStage? lifeStage = null)
    {
        const long H = WorldMillis.PerHour;
        long now = WorldMillis.ToHourFloor(nowMs);
        long next = long.MaxValue;
        var cause = WakeCause.Fallback;
        var current = npc.CurrentAction;
        var purpose = current == ActionType.Travel ? npc.TravelPurpose : current;
        bool feeding = purpose is ActionType.Eat or ActionType.Buy;
        bool resting = purpose == ActionType.Sleep;
        bool waterBound = current == ActionType.Travel && (LivingWorld.Simulation.Economy.Supply.WaterFetch.OnTheWay(world, npc)
                || LivingWorld.Simulation.Population.Presence.Encounters.OnTheWay(world, npc)) // #68: a ida ao encontro é igual
            && world.Invention is { } carry && !carry.CarriesOrHolds(npc.Id.Value);
        bool freightBound = !waterBound && LivingWorld.Simulation.Economy.Supply.Freight.OnTheWay(world, npc); // #179: o frete também segue até chegar
        waterBound |= freightBound;
        double urgency = needsRules.UrgencyThreshold;
        Consider(ref next, ref cause, NeedWakeMs(npc.HungerNeed, nowMs, urgency, feeding || waterBound), WakeCause.NeedCrossing);
        if (waterBound)
            Consider(ref next, ref cause, CrossingMs(npc.HungerNeed, nowMs, LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit), WakeCause.NeedCrossing);
        if (freightBound)
            Consider(ref next, ref cause, CrossingMs(npc.ThirstNeed, nowMs, LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit), WakeCause.NeedCrossing);
        Consider(ref next, ref cause, NeedWakeMs(npc.ThirstNeed, nowMs, urgency, feeding || waterBound), WakeCause.NeedCrossing);
        Consider(ref next, ref cause, NeedWakeMs(npc.SleepNeed, nowMs, urgency, resting || waterBound), WakeCause.NeedCrossing);
        long social = CrossingMs(npc.SocialNeed, nowMs, urgency);
        Consider(ref next, ref cause, waterBound ? NeedWakeMs(npc.SocialNeed, nowMs, urgency, true)
            : SelfCare.TooYoungToSeekCompany(world, npc) ? long.MaxValue // #978
            : social > nowMs ? social
            : npc.SocialNeed.ValueAtMs(nowMs) <= BehaviorDecisionSystem.SocialCriticalNeed ? nowMs + SocialRewakeHours * H : long.MaxValue,
            WakeCause.NeedCrossing);

        if (npc.ExtraNeeds is not null || npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action or LivingWorld.Simulation.Objects.SocialInteractions.Action } || world.ObjectCatalog?.Social is not null) // #255: o fim do uso e o cruzamento das necessidades do catálogo
            Consider(ref next, ref cause, LivingWorld.Simulation.Objects.HomeLife.NextWakeMs(world, npc, nowMs), WakeCause.NeedCrossing);

        bool arrivalPending = travelArrivalMs is { } pendingArrival && pendingArrival > nowMs;
        if (npc.CurrentAction is { } action && !arrivalPending)
            Consider(ref next, ref cause, SelfCare.IdleOrderEndMs(world, npc, action, npc.ActionStartedAtMs + LivingWorld.Simulation.Objects.ObjectUse.DurationMs(world, npc, action, catalog), nowMs), // #1010
                WakeCause.ActionEnd); // AD-197h: a duração em ms (a mesma conta da conclusão)
        if (npc.SleepRecoverPerHour > 0) Consider(ref next, ref cause, LivingWorld.Simulation.Objects.ObjectUse.RestedAtMs(world, npc, nowMs), WakeCause.ActionEnd); // playtest 7: acorda descansado
        if (!waterBound)
            Consider(ref next, ref cause, RoutineBoundaryWakeMs(npc, catalog, nowMs, world, lifeStage), WakeCause.RoutineBoundary);
        if (travelArrivalMs is { } arrival)
            Consider(ref next, ref cause, arrival, WakeCause.TravelArrival);
        long outing = long.MaxValue;
        if (LivingWorld.Simulation.Objects.SocialOuting.GiveUpDueMs(world, npc) is { } giveUpMs)
            outing = giveUpMs; // #398: a desistência de quem espera sem ninguém, no instante
        if (world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.DueMs(world, npc) is { } stayMs)
            outing = Math.Min(outing, stayMs); // #297: o fim da estada no largo, no instante
        if (world.ObjectCatalog?.Social is not null) outing = Math.Min(outing, LivingWorld.Simulation.Objects.SocialInteractions.BedtimeWaitEndMs(world, npc, nowMs)); // #475: o fim da espera pelo outro antes do carinho
        outing = Math.Min(outing, BehaviorDecisionSystem.OutdoorsWakeMs(world, npc, nowMs)); // #594: o fim da pausa de quem anda na rua perto de casa
        Consider(ref next, ref cause, outing, WakeCause.Attention);

        if (next == long.MaxValue) next = nowMs + H;
        if (next <= nowMs)
        {
            next = nowMs + H;
            cause = cause == WakeCause.NeedCrossing ? WakeCause.NeedAlreadyUrgent : WakeCause.Overdue;
            // #277: quem tem plano do dia (o sandbox) e já está abaixo de uma linha não espera uma hora para tentar de novo: tenta no passo do dado (quem acorda com fome não fica horas parado)
            if (npc.ExtraNeeds is not null && npc.CurrentAction != ActionType.Sleep && LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world) is { RetryMin: > 0 } retry && LivingWorld.Simulation.Objects.CriticalNeeds.RetryOpen(world, npc, retry, nowMs)) next = nowMs + LivingWorld.Simulation.Objects.CriticalNeeds.RetryMs(retry);
            // #410 (achado na fusão com #297/#398): a necessidade já urgente (o sono abaixo da linha) não empurra para uma hora depois a desistência de quem espera sozinho no largo nem o fim da
            // estada: a Helena, com sono 28, ficou 70 min sozinha no largo (a desistência era às 17:00, o despertar foi às 17:50)
            if (outing > nowMs && outing < next) { next = outing; cause = WakeCause.Attention; }
            // #1338: nem o olhar em volta de quem ainda tinha companhia ali: ela foi embora no minuto seguinte e o Seu Joaquim (semente 19) ficou 55 min sozinho no largo antes de reparar
            else if (LivingWorld.Simulation.Objects.SocialOuting.LookAgainMs(world, npc, nowMs) is { } look && look < next) { next = look; cause = WakeCause.Attention; }
            // #607: a chegada também é um instante marcado: quem viaja com o sono (ou a fome) já urgente ficava parado no fim da perna, "em viagem", até uma hora
            // depois da saída, e só então dormia, comia ou começava o turno. Quem mudou de motivo no meio do caminho e já andou o bastante para o destino novo chega no próximo tick
            if (travelArrivalMs is { } reach && reach < next && !(npc.TravelLegTo is { } to && world.IsExtraordinaryConstructCell(to))) { next = Math.Max(nowMs + 1, reach); cause = WakeCause.TravelArrival; }
        }
        // #958: o corpo conduzido à toa não recomeça a ação: passadas as horas dela, ficava sempre "atrasado" e só olhava de hora em hora (o aviso da saúde saiu 57 min depois da linha).
        // #908: sem o catálogo ninguém mais pergunta pelo fim da luta nem pela reserva cheia, atrasado ou não
        if (npc.ControllerId is not null && LivingWorld.Simulation.Objects.CriticalNeeds.DueMs(world, npc, nowMs) is var due && due < next) { next = due; cause = WakeCause.NeedCrossing; }
        world.WakeCounters.RecordScheduled(npc.Id.Value, cause, npc.CurrentAction);

        double reaction = AttributeMechanic.ReactionSpeedMultiplier(world, npc);
        if (reaction > 1) next = nowMs + Math.Max(1L, (long)Math.Ceiling((next - nowMs) / reaction));
        return next;
    }

    private static long NeedWakeMs(LazyNeed need, long nowMs, double urgencyThreshold, bool servedByCurrentAction)
    {
        long crossing = CrossingMs(need, nowMs, urgencyThreshold);
        return servedByCurrentAction && crossing <= nowMs ? long.MaxValue : crossing;
    }

    /// <summary>Instante (ms) em que a necessidade cruza o limiar de urgência; agora, se já cruzou.</summary>
    private static long CrossingMs(LazyNeed need, long nowMs, double urgencyThreshold)
    {
        if (need.DecayRatePerHour <= 0) return long.MaxValue;
        double value = need.ValueAtMs(nowMs);
        double target = 100 - urgencyThreshold;
        if (value <= 0 || value <= target) return nowMs;
        return nowMs + Math.Max(1L, (long)Math.Ceiling((value - target) / need.DecayRatePerHour * WorldMillis.PerHour));
    }

    /// <summary>Despertar por necessidade. Quem já está fazendo o que atende a necessidade (comer, dormir) não a
    /// reavalia a cada hora enquanto a ação não termina — a ação em curso é a resposta, e o fim dela acorda o
    /// NPC. Uma necessidade que ainda vai cruzar o limiar continua acordando-o no cruzamento.</summary>
    private static long NextNeedWake(LazyNeed need, long nowTick, double urgencyThreshold, bool servedByCurrentAction)
    {
        long crossing = NextThresholdCrossing(need, nowTick, urgencyThreshold);
        return servedByCurrentAction && crossing <= nowTick ? long.MaxValue : crossing;
    }

    /// <summary>Solidão não é necessidade de sobrevivência: enquanto não for crítica, não obriga o NPC a
    /// redecidir toda hora (quem se sente sozinho às 15 h não larga o turno; socializa na janela da rotina).
    /// Reavaliar a cada hora por causa dela era o maior gerador de despertares e quebrava o ritmo do dia.</summary>
    private static long NextSocialWake(LazyNeed social, long nowTick, double urgencyThreshold, bool busy = false)
    {
        // #469 (AD-346): no turno ou dormindo a solidão não acorda ninguém (nem a crítica, de 3 em 3 h): 9 em cada 10 desses despertares
        // não mudavam nada; o fim do turno ou do sono acorda e a janela da rotina decide
        if (busy) return long.MaxValue;
        long crossing = NextThresholdCrossing(social, nowTick, urgencyThreshold);
        if (crossing > nowTick) return crossing;
        return social.ValueAt(nowTick) <= BehaviorDecisionSystem.SocialCriticalNeed
            ? nowTick + SocialRewakeHours
            : long.MaxValue;
    }

    /// <summary>Quem está muito sozinho repensa isso de tempos em tempos, não a cada hora: solidão varia
    /// em dias. Medido (<c>docs/audits/realism-cadence.md</c>): 3 h deixa trabalho, sono e latência
    /// das necessidades idênticos e tira ~20% dos despertares.</summary>
    private const long SocialRewakeHours = 3;

    public static long NextThresholdCrossing(LazyNeed need, long nowTick, double urgencyThreshold)
    {
        if (need.DecayRatePerHour <= 0) return long.MaxValue;
        double value = need.ValueAt(nowTick);
        if (value <= 0) return nowTick;
        if (100 - value > urgencyThreshold) return nowTick;

        double target = 100 - urgencyThreshold;
        if (value <= target) return nowTick;
        long delta = (long)Math.Ceiling((value - target) / need.DecayRatePerHour);
        return nowTick + Math.Max(1, delta);
    }

    public static void RescheduleBatchParallel(
        IReadOnlyList<Npc> npcs, WorldState world, TickContext ctx, NeedsRules needsRules, ActionCatalog catalog, long now, int partitionCount)
    {
        var list = npcs as List<Npc> ?? npcs.ToList();
        if (partitionCount <= 1 || list.Count < partitionCount)
        {
            foreach (var npc in list.OrderBy(n => n.Id.Value))
                RescheduleAfterHour(world, ctx, npc, needsRules, catalog, now);
            return;
        }

        var nextTicks = new long[list.Count];
        Parallel.For(0, list.Count, i =>
            nextTicks[i] = ComputeNextWakeTick(list[i], needsRules, catalog, now, world));

        foreach (var (npc, index) in list.Select((npc, index) => (npc, index)).OrderBy(t => t.npc.Id.Value))
            ScheduleWake(world, ctx, npc.Id.Value, nextTicks[index]);
    }
}
