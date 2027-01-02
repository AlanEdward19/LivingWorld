using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — seleção por utilidade: bases, urgência de sobrevivência, trilha da decisão.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>O rastro é montado sob demanda: quase nenhuma decisão é gravada no
    /// <see cref="NpcCognitionLog"/>, e derivar pressões/oportunidades custava mais que a
    /// própria escolha da ação.</summary>
    internal readonly struct UtilityDecision(
        ActionType action, PendingPowerInvocation? pendingPower, Func<DecisionTrace> trace, WinnerRecount? recount = null,
        IReadOnlyList<UtilityContribution>? terms = null)
    {
        public ActionType Action { get; } = action;
        public PendingPowerInvocation? PendingPower { get; } = pendingPower;
        public DecisionTrace Trace => trace();

        /// <summary>Os termos de todas as ações pontuadas (só com o rastro ligado): o que a escuta do observatório lê (#143).</summary>
        public IReadOnlyList<UtilityContribution>? Terms { get; } = terms;

        /// <summary>AD-167: o que recontar a vencedora com os grupos precisa (só com o cérebro ligado).</summary>
        public WinnerRecount? Recount { get; } = recount;
    }

    /// <summary>Os dados para recontar a vencedora com os grupos do cérebro depois da escolha, só se ela for guardada (AD-167).</summary>
    internal readonly record struct WinnerRecount(
        DecisionContext Ctx, NeedsRules Rules, EconomyRules Economy, ActionType? ContinuityAction, ActionEligibility Eligibility,
        UtilityTerm? Knockout, short[]? Gains, double BestScore);

    /// <summary>Os grupos da vencedora em <c>groups[8..16)</c>: a mesma conta que a escolha fazia logo depois de pontuar (AD-160b), agora
    /// só quando a escolha vai ser guardada. Poder (não passa pelos grupos) ou nenhuma ação: zeros.</summary>
    private static void FillWinnerGroups(UtilityDecision decision, double[] groups)
    {
        Array.Clear(groups, BrainState.Groups, BrainState.Groups);
        if (decision.Recount is not { } r || double.IsNegativeInfinity(r.BestScore) || decision.Action == ActionType.UsePower) return;
        var foresight = r.Ctx.ForesightPreviews ?? ForesightMechanic.EmptyPreviews;
        var winner = new WithBrain(r.Gains ?? NoGains, groups, BrainState.Groups);
        ScoreOf(r.Ctx, decision.Action, r.Rules, r.Economy, r.ContinuityAction, r.Eligibility, foresight, null, r.Knockout, ref winner);
    }

    /// <summary>Escolhe ação por utility e expõe <see cref="DecisionTrace"/> volátil.
    /// Foresight entra via <see cref="DecisionContext.ForesightPreviews"/>
    /// — dicionário vazio compartilhado no caminho comum, sem parâmetro paralelo omnisciente.</summary>
    internal static UtilityDecision SelectByUtility(
        DecisionContext ctx, NeedsRules rules, EconomyRules economy, ActionType? continuityAction,
        PowerUtilityRules? powerRules = null,
        WakeReason wakeReason = WakeReason.UrgentNeed,
        ActionType? previousIntent = null,
        bool captureTrace = true,
        ActionEligibility eligibility = default,
        UtilityTerm? knockout = null,
        short[]? brainGains = null,
        double[]? brainGroups = null,
        bool recountWinner = false)
    {
        var utilityRules = PowerUtilityRules.Resolve(powerRules);
        var foresight = ctx.ForesightPreviews ?? ForesightMechanic.EmptyPreviews;
        PendingPowerInvocation? bestPending = null;
        // O rastro só é montado para quem é gravado no log de cognição; sem ele, nada de lista, fecho nem delegate por decisão
        var scored = captureTrace ? new List<(ActionType Action, double Score)>(AllActions.Length + ctx.PowerOpportunities.Count) : null;
        var terms = captureTrace ? new List<UtilityContribution>(AllActions.Length * 4) : null;

        ActionType best;
        double bestScore;
        if (brainGains is null)
        {
            var none = default(NoBrain);
            (best, bestScore) = ScoreActions(ctx, rules, economy, continuityAction, eligibility, foresight, terms, knockout, scored, ref none, null);
        }
        else
        {
            // AD-142: brainGroups[8..16) = os grupos da vencedora (para o NPC aprender na conclusão). AD-160: só a vencedora precisa
            // deles; ela é recontada uma vez com os grupos, em vez de cada ação escrevê-los (311 → ~280 ns por decisão)
            var lens = new WithBrain(brainGains, null, 0);
            (best, bestScore) = ScoreActions(ctx, rules, economy, continuityAction, eligibility, foresight, terms, knockout, scored, ref lens, null);
        }

        WinnerRecount? recount = recountWinner
            ? new WinnerRecount(ctx, rules, economy, continuityAction, eligibility, knockout, brainGains, bestScore)
            : null;

        // AD-160b: os grupos da vencedora vão para o aprendizado mesmo quando os ganhos não pesaram (corpo decidindo, ganhos todos
        // zero): a conta é a da utilidade pura e só a vencedora é recontada
        if (brainGroups is not null)
        {
            Array.Clear(brainGroups, BrainState.Groups, BrainState.Groups);
            if (!double.IsNegativeInfinity(bestScore))
            {
                var winner = new WithBrain(brainGains ?? NoGains, brainGroups, BrainState.Groups);
                ScoreOf(ctx, best, rules, economy, continuityAction, eligibility, foresight, null, knockout, ref winner);
            }
        }

        foreach (var opp in ctx.PowerOpportunities)
        {
            if (!eligibility.Allows(ActionType.UsePower))
                break;
            if (opp.Pull <= 0) continue; // #217: ninguém o quer agora; só quem conduz o corpo escolhe

            // Spec edge: mechanic/candidate scoring failure is isolated — exclude this
            // opportunity from comparison; other candidates and fixed ActionTypes continue.
            double score;
            try
            {
                score = PowerOpportunityUtility(opp, ctx, utilityRules, rules.Psyche.KnowledgeOrDefault);
            }
            catch
            {
                continue;
            }

            scored?.Add((ActionType.UsePower, score));
            if (score > bestScore)
            {
                bestScore = score;
                best = ActionType.UsePower;
                bestPending = new PendingPowerInvocation(
                    opp.PowerId, opp.MechanicToken, opp.SuggestedTarget);
                if (brainGroups is not null) Array.Clear(brainGroups, BrainState.Groups, BrainState.Groups); // poder não passa pelos grupos
            }
        }

        if (scored is null)
            return new UtilityDecision(best, bestPending, NoTrace, recount);

        return TracedDecision(ctx, wakeReason, previousIntent, best, bestScore, scored, terms!, bestPending, recount);
    }

    /// <summary>As ações fixas, pela utilidade, especializada pelo jeito de ver o cérebro (sem cérebro, o laço de antes).</summary>
    private static (ActionType Best, double BestScore) ScoreActions<TLens>(
        DecisionContext ctx, NeedsRules rules, EconomyRules economy, ActionType? continuityAction, ActionEligibility eligibility,
        IReadOnlyDictionary<ActionType, ResolutionResult> foresight, List<UtilityContribution>? terms, UtilityTerm? knockout,
        List<(ActionType Action, double Score)>? scored, ref TLens lens, double[]? groups)
        where TLens : struct, IBrainLens
    {
        var best = ActionType.Eat;
        double bestScore = double.NegativeInfinity;
        if (groups is not null) Array.Clear(groups, BrainState.Groups, BrainState.Groups);
        foreach (var action in AllActions)
        {
            // Fase 21: quem ainda não alcançou o marco da ação nem a considera (filtro antes da pontuação, não nota zero).
            if (!eligibility.Allows(action))
                continue;

            double score = ScoreOf(ctx, action, rules, economy, continuityAction, eligibility, foresight, terms, knockout, ref lens);

            scored?.Add((action, score));
            if (score > bestScore)
            {
                bestScore = score;
                best = action;
                if (groups is not null)
                    for (int i = 0; i < BrainState.Groups; i++) groups[BrainState.Groups + i] = groups[i];
            }
        }

        return (best, bestScore);
    }

    private static readonly Func<DecisionTrace> NoTrace = static () =>
        throw new InvalidOperationException("decisão sem captura de rastro (captureTrace: false)");

    /// <summary>Em método próprio: o compilador aloca o fecho no início do método que o declara.</summary>
    private static UtilityDecision TracedDecision(
        DecisionContext ctx, WakeReason wakeReason, ActionType? previousIntent, ActionType best, double bestScore,
        List<(ActionType Action, double Score)> scored, List<UtilityContribution> terms, PendingPowerInvocation? bestPending,
        WinnerRecount? recount = null) =>
        new(best, bestPending, () => BuildDecisionTrace(ctx, wakeReason, previousIntent, best, bestScore, scored, terms), recount, terms);

    /// <summary>Rastro feito só do que decidiu (AD-138, achado 11): as pressões e os fatores são os termos da utilidade da ação
    /// vencedora, com o peso que tiveram; os negativos são os termos que tiraram dela e as alternativas com a nota que tiveram.
    /// Nada que não entrou na soma aparece.</summary>
    private static DecisionTrace BuildDecisionTrace(
        DecisionContext ctx,
        WakeReason wakeReason,
        ActionType? previousIntent,
        ActionType winner,
        double winningUtility,
        List<(ActionType Action, double Score)> scored,
        List<UtilityContribution> terms)
    {
        var winnerTerms = terms.Where(t => t.Action == winner).ToList();
        var topPressures = PressureModel.FromTerms(winnerTerms)
            .OrderByDescending(p => p.Intensity)
            .ThenBy(p => p.Kind, StringComparer.Ordinal)
            .Take(3)
            .ToList();

        var ordered = scored
            .GroupBy(s => s.Action)
            .Select(g => (Action: g.Key, Score: g.Max(x => x.Score)))
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Action)
            .ToList();

        var alternatives = ordered
            .Where(s => s.Action != winner)
            .Take(3)
            .Select(s => s.Action)
            .ToList();

        var positives = winnerTerms
            .Where(t => t.Value > 0)
            .OrderByDescending(t => t.Value)
            .ThenBy(t => t.Term)
            .Select(t => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{t.Term}:{t.Value:+0.#;-0.#}"))
            .ToList();

        var negatives = winnerTerms
            .Where(t => t.Value < 0)
            .OrderBy(t => t.Value)
            .ThenBy(t => t.Term)
            .Select(t => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{t.Term}:{t.Value:+0.#;-0.#}"))
            .ToList();
        var blocking = new List<string>();
        foreach (var alt in ordered.Where(s => s.Action != winner).Take(3))
        {
            negatives.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"vs {alt.Action}:{alt.Score:0.#}"));
            if (alt.Score < 0 || alt.Score + 25 < winningUtility)
                blocking.Add($"{alt.Action}:outscored");
        }

        // só as oportunidades que concorreram (candidatos de poder pontuados); o resto do que o NPC sabe não entrou na escolha
        var opportunities = winner == ActionType.UsePower || scored.Any(s => s.Action == ActionType.UsePower)
            ? ctx.PowerOpportunities.Take(2)
                .Select(o => new Opportunity(OpportunityModel.ExtraordinaryCapability,
                    scored.Where(s => s.Action == ActionType.UsePower).Select(s => s.Score).DefaultIfEmpty(0).Max(), o.MechanicToken))
                .ToList()
            : (IReadOnlyList<Opportunity>)[];

        return new DecisionTrace(
            WakeReason: wakeReason,
            PreviousIntent: previousIntent,
            TopPressures: topPressures,
            KnownOpportunities: opportunities,
            Winner: winner,
            WinningUtility: winningUtility,
            TopPositiveFactors: positives,
            TopNegativeFactors: negatives,
            BlockingFactors: blocking,
            KnownAlternatives: alternatives);
    }

    /// <summary>Utility de candidato dinâmico de poder:
    /// <c>Urgency×w − Cost×w − Risk×w + Reliability×w</c>.</summary>
    internal static double PowerOpportunityUtility(
        PowerOpportunity opp, DecisionContext ctx, PowerUtilityRules rules, KnowledgeRules? knowledge = null)
    {
        double urgency = PowerUrgencyOf(ctx, opp, knowledge ?? KnowledgeRules.Default);
        double reliabilityBonus = string.Equals(opp.Reliability, "Guaranteed", StringComparison.Ordinal)
            ? 1.0
            : string.Equals(opp.Reliability, "ResolutionCheck", StringComparison.Ordinal)
                ? 0.35
                : 0.1;

        return rules.UrgencyWeight * urgency
            - rules.CostWeight * (double)opp.EstimatedCost * 10.0
            - rules.RiskWeight * opp.EstimatedRisk * 100.0
            + rules.ReliabilityWeight * reliabilityBonus * 25.0;
    }

    /// <summary>Urgência contextual: déficit máximo de needs + boost ReachDestinationUrgently
    /// para teleport/movimento quando memória de ameaça ou necessidade de deslocamento.</summary>
    internal static double PowerUrgencyOf(DecisionContext ctx, PowerOpportunity opp, KnowledgeRules knowledge)
    {
        if (opp.Pull is { } pull) return pull; // #217: o motivo é alguém, não o corpo
        double urgency = Math.Max(
            Math.Max(Deficit(ctx.Needs.Hunger), Deficit(ctx.Needs.Thirst)),
            Math.Max(Deficit(ctx.Needs.Sleep), Deficit(ctx.Needs.Social)));

        bool reachUrgent = AlarmOf(ctx, knowledge) > 0;
        bool locomotion = opp.MechanicToken.StartsWith("npc.teleport", StringComparison.Ordinal)
            || opp.MechanicToken.StartsWith("movement.", StringComparison.Ordinal);

        if (reachUrgent && locomotion)
            urgency = Math.Max(urgency, 95.0);

        return urgency;
    }

    /// <summary>Fator de utility a partir do preview de foresight:
    /// desfecho ruim → fator &lt; 1; sucesso → fator ≥ 1; PartialSuccess neutro.</summary>
    internal static double ForesightUtilityFactor(ResolutionResult preview) => preview switch
    {
        ResolutionResult.CriticalSuccess => 1.5,
        ResolutionResult.Success => 1.25,
        ResolutionResult.PartialSuccess => 1.0,
        ResolutionResult.Failure => 0.35,
        ResolutionResult.CriticalFailure => 0.1,
        _ => 1.0,
    };

    /// <summary>Bônus só quando memória/crença/relação estão presentes —
    /// listas vazias → 0, comportamento idêntico ao pré-DecisionContext (golden preservado). Devolve o termo nomeado.</summary>
    private static (UtilityTerm Term, double Bonus) ContextFactorBonus(DecisionContext ctx, ActionType action, EconomyRules economy, KnowledgeRules knowledge)
    {
        const double factorBonus = 40.0;
        return action switch
        {
            ActionType.Travel when AlarmOf(ctx, knowledge) is > 0 and var alarm => (UtilityTerm.ThreatMemory, factorBonus * alarm),
            ActionType.Buy when CanActOnScarcityBelief(ctx, economy) && Knows(ctx.RelevantBeliefs, KnowledgeKind.Scarcity) => (UtilityTerm.ScarcityBelief, factorBonus),
            ActionType.Socialize when HasStrongBond(ctx.KnownRelationships) => (UtilityTerm.StrongBond, factorBonus),
            _ => (UtilityTerm.Baseline, 0.0),
        };
    }

    /// <summary>A crença de escassez só leva ao mercado quem pode agir sobre ela: tem com que pagar e a despensa da casa está abaixo
    /// da meta. Sem isso a crença tirava do trabalho (e da renda) quem não comprava nada, e a população do mundo ao vivo caía.</summary>
    private static bool CanActOnScarcityBelief(DecisionContext ctx, EconomyRules economy)
    {
        if (ctx.WalletAmount < 1 || !ctx.CanPayFood || ctx.ShopperOut) return false; // AD-148: sem pagar ou com alguém da casa já indo
        if (!economy.Enabled || ctx.Household is not { } household) return true;
        long scarcest = Math.Min(
            economy.FoodIn(household.Stock),
            household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId)));
        return scarcest < Math.Max(1, household.Members.Count) * ctx.ProvisionTargetDays;
    }

    /// <summary>Confiança ou afeto a partir de que o vínculo é forte.</summary>
    internal const int StrongBond = 60;

    private static bool HasStrongBond(IReadOnlyList<RelationshipFact> known) =>
        known is LazyRelationshipFacts lazy
            ? lazy.AnyBondAtLeast(StrongBond)
            : known.Any(r => r.Trust >= StrongBond || r.Affection >= StrongBond);

    /// <summary>#145: o alarme mais forte entre as ameaças e traições de que se lembra (pelo tipo, nunca pelo texto), agora: some em dias.
    /// Lido aqui, e não ao montar o contexto, porque o contexto reaproveita as memórias enquanto nenhuma muda.</summary>
    private static double AlarmOf(DecisionContext ctx, KnowledgeRules rules)
    {
        double most = 0;
        for (int i = 0; i < ctx.RelevantMemories.Count; i++)
            most = Math.Max(most, LivingWorld.Simulation.Cognition.KnowledgeMechanic.AlarmOf(rules, ctx.RelevantMemories[i], ctx.Tick));
        return most;
    }

    private static bool Knows(IReadOnlyList<Knowledge> known, KnowledgeKind kind)
    {
        for (int i = 0; i < known.Count; i++)
            if (known[i].Kind == kind) return true;
        return false;
    }

    internal static double UtilityBaseOf(DecisionContext ctx, ActionType action, EconomyRules economy, ActionEligibility eligibility) => action switch
    {
        ActionType.Eat => EatUtilityOf(ctx, economy) * (1.0 + ctx.Comfort.Eat),
        ActionType.Sleep => SurvivalDeficit(ctx.Needs.Sleep) * (1.0 + ctx.Comfort.Sleep),
        ActionType.Socialize => Deficit(ctx.Needs.Social),
        ActionType.Buy => BuyUtilityOf(ctx, economy),
        ActionType.Work or ActionType.Travel or ActionType.Idle => NonNeedBaselineUtility,
        ActionType.UsePower => 0.0, // só vence via candidatos PowerOpportunity
        ActionType.Steal => 0.0, // só entra por TheftResolver.Wants
        ActionType.Cry => CryUtilityOf(ctx, eligibility),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "ActionType desconhecido"),
    };

    /// <summary>Chorar vale a fome de quem ainda não tem palavras: o choro some conforme a linguagem aparece
    /// (<c>1 − progresso de Language</c>), então não há script de bebê nem idade escrita aqui. Sem estado de
    /// desenvolvimento (adulto) não pontua. Empata com Comer quando há mantimento, e Comer vence o empate (id menor).</summary>
    private static double CryUtilityOf(DecisionContext ctx, ActionEligibility eligibility) =>
        eligibility.IsDeveloping
            ? SurvivalDeficit(ctx.Needs.Hunger) * (1.0 - eligibility.Language)
            : 0.0;

    /// <summary>#278 (ADR-0054 b): o déficit de uma necessidade com o fator de urgência do plano do dia: abaixo da linha que o plano pôs (hora do hábito, projeção do turno) a necessidade pesa ao menos o piso das que não são
    /// de sobrevivência, mais o quanto falta até a linha. Sem plano (<paramref name="planLine"/> 0) é o déficit de sempre.</summary>
    private static double PlannedDeficit(int need, double planLine) =>
        planLine > need ? Math.Max(SurvivalDeficit(need), NonNeedBaselineUtility + (planLine - need)) : SurvivalDeficit(need);

    internal static double EatUtilityOf(DecisionContext ctx, EconomyRules economy)
    {
        double hungerDeficit = PlannedDeficit(ctx.Needs.Hunger, ctx.PlanHungerLine), thirstDeficit = PlannedDeficit(ctx.Needs.Thirst, ctx.PlanThirstLine);
        double deficit = Math.Max(hungerDeficit, thirstDeficit);
        if (!economy.Enabled) return deficit;
        if (ctx.Household is not { } household) return deficit;

        bool hasFood = !ctx.LeavesMeal && economy.FoodIn(household.Stock) >= 1; // #1358: a porção da criança não é comida para ele
        bool hasWater = household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId)) >= 1;
        if (!hasFood && !hasWater) return NonNeedBaselineUtility / 2;

        // Comer só vale pela necessidade que a despensa consegue servir: com comida e sem água, a sede crítica não
        // faz de Comer a melhor ação (era assim que o NPC ficava "comendo" ao lado do mercado até morrer de sede).
        double servable = Math.Max(hasFood ? hungerDeficit : 0, hasWater ? thirstDeficit : 0);
        return servable;
    }

    private static double BuyUtilityOf(DecisionContext ctx, EconomyRules economy, double patience = 1)
    {
        if (!economy.Enabled) return NonNeedBaselineUtility;
        if (ctx.Household is not { } household)
            return NonNeedBaselineUtility;

        long food = ctx.LeavesMeal ? 0 : economy.FoodIn(household.Stock);
        long water = household.Stock.GetValueOrDefault(new ResourceType(economy.WaterResourceId));
        // AD-148 (item 46): sem moeda para uma unidade de comida a fome não leva ao mercado; a água sem moeda ainda sai do poço
        bool needsFood = food < 1 && ctx.CanPayFood;
        bool needsWater = water < 1;
        double provision = ctx.ShopperOut ? 0 : ProvisionPressureOf(ctx, household, ctx.CanPayFood ? Math.Min(food, water) : water, patience);
        // #253 (AD-288): nada a comprar (despensa na meta) é uma ida que não traz nada: vale abaixo do à toa. Era o empate do piso (50) que
        // deixava quem tinha a necessidade urgente que não se resolve (a solidão recolhida) parado dias "comprando" na banca, sem ir ao turno
        if (!needsFood && !needsWater) return provision > 0 ? Math.Max(NonNeedBaselineUtility, provision) : NonNeedBaselineUtility / 2;

        double own = Math.Max(needsFood ? SurvivalDeficit(ctx.Needs.Hunger) : 0, needsWater ? SurvivalDeficit(ctx.Needs.Thirst) : 0);
        // AD-148: alguém da casa já foi comprar; só a própria necessidade crítica não espera por ele
        if (ctx.ShopperOut && own <= CriticalDeficit) own = 0;
        return Math.Max(own, provision);
    }

    /// <summary>Quem tem dinheiro abastece a casa antes de ela esvaziar, e não só quando sente fome
    /// (crianças sem renda dependem disso): sobe de ~55 com 2 dias de estoque por membro até 130 com
    /// a despensa vazia — acima do que o peso de personalidade dá a Work.</summary>
    private static double ProvisionPressureOf(DecisionContext ctx, HouseholdSnapshot household, long scarcestStock, double patience = 1)
    {
        if (ctx.WalletAmount < 1) return 0;
        int members = Math.Max(1, household.Members.Count);
        double daysPerMember = (double)scarcestStock / members;
        double shortfall = 1.0 - daysPerMember / (ctx.ProvisionTargetDays * patience);
        return shortfall <= 0 ? 0 : 55 + 75 * Math.Min(1.0, shortfall);
    }

    /// <summary>#1442: o corpo que o jogador deixou se cuidar não tem lazer a escolher: "à toa" é só a falta de ordem, e a viagem sem motivo também. O jeito da pessoa (até 3×), o cérebro e o que já
    /// fazia punham o à toa acima de uma necessidade urgente (com sono 23, 77,5 contra 77), e sem a rotina do morador ninguém a levava à cama. Aqui vale a necessidade urgente que tem como ser
    /// atendida (a despensa, a compra que se paga, o sono); sem nenhuma, fica a escolha da utilidade.</summary>
    private static ActionType CareOverLeisure(DecisionContext ctx, NeedsRules rules, EconomyRules economy, ActionEligibility eligibility, ActionType choice)
    {
        if (choice is not (ActionType.Idle or ActionType.Travel)) return choice;
        double most = rules.UrgencyThreshold;
        void Weigh(ActionType action, double value)
        {
            if (value > most && eligibility.Allows(action)) (most, choice) = (value, action);
        }
        if (IsUrgent(ctx.Needs.Hunger, rules) || IsUrgent(ctx.Needs.Thirst, rules))
        {
            Weigh(ActionType.Eat, EatUtilityOf(ctx, economy));
            Weigh(ActionType.Buy, BuyUtilityOf(ctx, economy));
        }
        if (IsUrgent(ctx.Needs.Sleep, rules)) Weigh(ActionType.Sleep, SurvivalDeficit(ctx.Needs.Sleep));
        return choice;
    }

    private static int Deficit(int need) => 100 - need;

    /// <summary>Déficit linear até <see cref="CriticalDeficit"/>; acima dele cada ponto vale
    /// <c>1 + CriticalEscalation</c> — a urgência dispara quando a necessidade vira crítica.</summary>
    private static double SurvivalDeficit(int need)
    {
        int deficit = Deficit(need);
        return deficit <= CriticalDeficit ? deficit : deficit + (deficit - CriticalDeficit) * CriticalEscalation;
    }

    internal static ActionType ResolveWithStepCap(
        long npcId, ActionType initial, WorldState world, Npc npc, MarketIndex marketIndex, int maxSteps)
    {
        var current = initial;
        for (int step = 0; step < maxSteps; step++)
        {
            var next = RefineForLocation(world, npc, current, marketIndex);
            if (next == current) return current;
            current = next;
        }

        var final = RefineForLocation(world, npc, current, marketIndex);
        throw new TickBudgetExceededException(
            $"npc {npcId}: seleção de ação não convergiu em {maxSteps} passos — ações empatadas em ciclo ({current} <-> {final})",
            maxSteps);
    }

    /// <summary>Overload for tests that supply a custom refine step without capturing world state.</summary>
    internal static ActionType ResolveWithStepCap(long npcId, ActionType initial, Func<ActionType, ActionType> refine, int maxSteps)
    {
        var current = initial;
        for (int step = 0; step < maxSteps; step++)
        {
            var next = refine(current);
            if (next == current) return current;
            current = next;
        }

        var final = refine(current);
        throw new TickBudgetExceededException(
            $"npc {npcId}: seleção de ação não convergiu em {maxSteps} passos — ações empatadas em ciclo ({current} <-> {final})",
            maxSteps);
    }
}
