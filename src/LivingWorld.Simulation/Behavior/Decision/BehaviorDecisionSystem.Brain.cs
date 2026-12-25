using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — o cérebro fora da escolha urgente (AD-160b): o que a ação concluída ensinou e o tempo livre.
public sealed partial class BehaviorDecisionSystem
{
    private static readonly ActionType[] LeisureChoices = [ActionType.Socialize, ActionType.Idle, ActionType.Sleep, ActionType.Work];
    private static readonly short[] NoGains = new short[BrainState.Actions * BrainState.Groups];

    /// <summary>Último valor do estado medido (AD-160b): o fim de uma ação é o começo da próxima, então o valor medido ao concluir
    /// serve à escolha seguinte do mesmo NPC no mesmo tick sem medir de novo. Cache de uma função pura do mundo naquele ponto:
    /// reaberto de um snapshot, o tick refaz a mesma sequência. #771: a chave é o instante em ms, não a hora: no passo fino a escolha
    /// das 8:55 usava o valor medido às 8:05, e o mundo reaberto entre as duas media de novo e divergia.</summary>
    [ThreadStatic] private static (WorldState? World, long Npc, long AtMs, double Value) _lastValue;

    private static double BrainValueAt(WorldState world, Npc npc, long now)
    {
        var last = _lastValue;
        if (ReferenceEquals(last.World, world) && last.Npc == npc.Id.Value && last.AtMs == world.CurrentDate.TotalMilliseconds) return last.Value;
        double value = BrainMechanic.ValueOf(world, npc, now).Total;
        _lastValue = (world, npc.Id.Value, world.CurrentDate.TotalMilliseconds, value);
        return value;
    }

    /// <summary>A ação guardada terminou: a recompensa é a variação do valor do estado entre o começo e o fim dela (AD-160b), mais o
    /// salário que a jornada rende quando é trabalho; no AD-142, o alívio medido antes e depois do efeito.</summary>
    private static void BrainLearnOnCompletion(
        WorldState world, Npc npc, ActionType action, BrainMechanic.Felt feltBefore, long startedAt, long now, TickContext ctx)
    {
        var rules = world.BrainRules!;
        double reward;
        if (rules.ValuesSustenance)
        {
            double end = BrainMechanic.ValueOf(world, npc, now).Total;
            _lastValue = (world, npc.Id.Value, world.CurrentDate.TotalMilliseconds, end);
            reward = end - npc.Brain!.PendingValue
                + (action == ActionType.Work ? BrainMechanic.WageCredit(world, npc, now - startedAt) : 0);
        }
        else
        {
            reward = BrainMechanic.Reward(feltBefore, FeltNow(world, npc, now), ProvisionTargetDays);
        }

        BrainMechanic.Learn(world, npc, action, reward, stepped: rules.GainStep > 1);
    }

    /// <summary>Depois de uma escolha pela utilidade: guarda a participação dos grupos e o valor do estado no começo. AD-160b: só a
    /// escolha cujo desfecho vai ensinar — a que começa uma ação; quem decide continuar o que já faz mantém a que a começou (e não
    /// mede o estado de novo).</summary>
    private static void BrainRemember(
        WorldState world, Npc npc, ActionType chosen, ReadOnlySpan<double> groups, long now, bool justCompleted)
    {
        if (!BrainRememberStores(npc, chosen, justCompleted)) return;
        BrainMechanic.Remember(npc, chosen, groups, world.BrainRules!.ValuesSustenance ? BrainValueAt(world, npc, now) : 0);
    }

    /// <summary>A escolha vai ser guardada: começa uma ação (ou a que segue não é a guardada).</summary>
    private static bool BrainRememberStores(Npc npc, ActionType chosen, bool justCompleted) =>
        justCompleted || chosen != npc.CurrentAction || npc.Brain?.PendingAction != chosen;

    /// <summary>Tempo livre pesado pelo cérebro (AD-160b): na hora em que a rotina diz Conversar ou Ficar à toa, o NPC escolhe entre
    /// conversar, ficar à toa, deitar mais cedo (se a rotina manda dormir nas próximas <see cref="EarlyBedHours"/> horas) e ficar
    /// mais no trabalho (se ainda está nele), com a mesma forma da utilidade (necessidade × temperamento + hábito da rotina), cada
    /// grupo com o ganho que ele herdou e aprendeu: dois vizinhos do mesmo ofício passam a ter tardes diferentes. Com fome ou sede crítica não chega aqui (é urgência); o corpo vem antes. Uma escolha que
    /// muda a ação fica guardada para ensinar pelo que rendeu; a rotina que não passa pelo cérebro esquece a escolha anterior.</summary>
    private static ActionType BrainWeighsRoutine(
        WorldState world, Npc npc, ActionType routine, long now, bool justCompleted, ActionCatalog catalog, LifeStage stage)
    {
        var rules = world.BrainRules!;
        if (!rules.WeighsLeisure || routine is not (ActionType.Idle or ActionType.Socialize))
        {
            if (npc.Brain?.PendingAction is not null && (justCompleted || routine != npc.CurrentAction))
            {
                npc.Brain.Forget(); // a rotina escolheu: o desfecho não ensina os grupos da escolha anterior
                npc.TouchBrain();
            }
            return routine;
        }

        // o corpo antes do gosto: com fome ou sede abaixo do piso o tempo livre é o da rotina (quem escolhia conversar ou passear
        // com sede saía de perto da água: +34 h de sede crítica longe de casa por pessoa-ano, AD-160b)
        if (npc.HungerAt(now) < rules.LeisureNeedFloor || npc.ThirstAt(now) < rules.LeisureNeedFloor) return routine;

        // AD-160b: decide na fronteira da rotina (ao entrar no tempo livre ou quando a rotina muda de faixa), não a cada despertar
        // nem a cada ação concluída: quem escolheu conversar ou ficar à toa segue nisso até a faixa acabar (era o maior custo do
        // cérebro por NPC-tick)
        if (rules.LeisureKeepsChoice && npc.CurrentAction is ActionType.Socialize or ActionType.Idle
            && !RoutineSlotStarts(world, npc, catalog, stage))
            return npc.CurrentAction.Value;

        var gains = npc.Brain?.Gains ?? NoGains;
        double continuity = world.NeedsRules.ContinuityBonus;
        var best = routine;
        double bestScore = double.NegativeInfinity;
        Span<double> bestGroups = stackalloc double[BrainState.Groups];
        bool bedSoon = rules.LeisureEarlyBed && BedtimeWithin(world, npc, catalog, stage, EarlyBedHours);
        // fica mais no trabalho só quem não está com fome nem sede (longe da despensa a sede chega ao crítico antes de voltar)
        // #149: o turno que segue a luz já é a lida que o dia dá: acabou, acabou. Quem escolhia ficar estava a uma célula do posto, "voltava" a ele e na chegada já não estava no trabalho: ia para casa com duas decisões a mais
        bool atWork = rules.LeisureStaysAtWork && npc.CurrentAction == ActionType.Work && npc.Employer is not null
            && npc.HungerAt(now) >= StayAwayNeedFloor && npc.ThirstAt(now) >= StayAwayNeedFloor
            && !LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.FollowsTheLight(world, npc);
        foreach (var action in LeisureChoices)
        {
            if (action == ActionType.Sleep && !bedSoon || action == ActionType.Work && !atWork) continue;
            // trocar o convívio da rotina por ficar à toa: o passeio à toa anda mais (um passo a cada 2 h contra 3 h) e leva para
            // longe da água (AD-160b, LeisureMayIdle)
            if (action == ActionType.Idle && routine != ActionType.Idle && !rules.LeisureMayIdle) continue;
            double baseValue = action switch
            {
                // AD-180: sair para conversar pesa o tempo lá fora (chuva, neve, tempestade, geada de dia)
                ActionType.Socialize => Deficit(npc.SocialAt(now)) * (1 - OutingWeather(world, npc)),
                ActionType.Sleep => SurvivalDeficit(npc.SleepAt(now)),
                _ => NonNeedBaselineUtility,
            };
            double temperament = baseValue * (LivingWorld.Domain.Behavior.PersonalityWeighting.WeightOf(npc.Personality, action) - 1);
            double habit = action == routine ? continuity : 0;
            int row = (int)action * BrainState.Groups;
            double b = baseValue * (1 + gains[row + (int)UtilityGroup.Base] * 0.001);
            double p = temperament * (1 + gains[row + (int)UtilityGroup.Personality] * 0.001);
            double h = habit * (1 + gains[row + (int)UtilityGroup.Continuity] * 0.001);
            double score = b + p + h;
            if (score <= bestScore) continue;
            bestScore = score;
            best = action;
            bestGroups.Clear();
            bestGroups[(int)UtilityGroup.Base] = b;
            bestGroups[(int)UtilityGroup.Personality] = p;
            bestGroups[(int)UtilityGroup.Continuity] = h;
        }

        // o tempo livre pesa o que o NPC aprendeu nas escolhas de verdade (as urgentes); guardar e aprender de cada faixa de lazer
        // custava ~4% de CPU e bytes de snapshot para pouca diferença (AD-160b, LeisureLearns)
        if (rules.LeisureLearns && (justCompleted || best != npc.CurrentAction))
            BrainRemember(world, npc, best, bestGroups, now, justCompleted);
        else if (npc.Brain?.PendingAction is not null && best != npc.Brain.PendingAction)
        {
            npc.Brain.Forget(); // a escolha anterior não ensina pelo desfecho desta
            npc.TouchBrain();
        }
        return best;
    }

    /// <summary>AD-180: quanto o tempo do lugar tira da vontade de sair para conversar (0 com o tempo desligado ou bom).</summary>
    private static double OutingWeather(WorldState world, Npc npc) =>
        world.WeatherOn ? world.ClimateRules.Weather!.OutingWeatherPenalty * LivingWorld.Simulation.Climate.WeatherNow.OutingDiscomfort(world, npc.CurrentLocation) : 0;

    /// <summary>Quantas horas antes da hora de dormir da rotina o NPC pode escolher deitar (AD-160b).</summary>
    private const int EarlyBedHours = 2;

    /// <summary>#412: quantos cuidados a rotina da noite emenda, no máximo, num despertar de hora cheia (uma trava: eles acabam antes, quando a hora enche).</summary>
    private const int MaxChainedCares = 8;

    /// <summary>Fome e sede mínimas para ficar além do turno (AD-160b).</summary>
    private const int StayAwayNeedFloor = 50;

    /// <summary>Esta hora começa uma faixa nova da rotina do NPC (a ação da rotina difere da hora anterior).</summary>
    private static bool RoutineSlotStarts(WorldState world, Npc npc, ActionCatalog catalog, LifeStage stage)
    {
        var profession = NoneIfSentinel(npc.Profession);
        long hour = world.CurrentDate.TotalHours;
        return LivingWorld.Simulation.Careers.CareerRoutine.At(world, npc, catalog, profession, stage, hour)
            != LivingWorld.Simulation.Careers.CareerRoutine.At(world, npc, catalog, profession, stage, hour - 1); // #285: o horário do cargo no local é a rotina
    }

    /// <summary>A rotina do NPC manda dormir em até <paramref name="hours"/> horas.</summary>
    private static bool BedtimeWithin(WorldState world, Npc npc, ActionCatalog catalog, LifeStage stage, int hours)
    {
        var profession = NoneIfSentinel(npc.Profession);
        long hour = world.CurrentDate.TotalHours;
        for (int k = 1; k <= hours; k++)
            if (LivingWorld.Simulation.Careers.CareerRoutine.At(world, npc, catalog, profession, stage, hour + k) == ActionType.Sleep) return true;
        return false;
    }
}
