using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.History.Queries;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>Constrói <see cref="DecisionContext"/> on-demand por wake.
/// Não persiste; não referencia o <see cref="WorldState"/> no tipo resultante.</summary>
public static class DecisionContextBuilder
{
    /// <summary>Máximo de memórias recuperadas por wake (P1b; dirty-cache em P2a).</summary>
    public const int DefaultMemoryRecallCount = 5;

    public static DecisionContext Build(
        WorldState world, Npc npc, long tick, LlmRules? llmRules = null, double provisionTargetDays = 2.0,
        long foodUnitPrice = 0, bool shopperOut = false, bool foodStallKnownEmpty = false, double marketDanger = 0) =>
        Build(world, npc, tick, null, llmRules, provisionTargetDays, foodUnitPrice, shopperOut, foodStallKnownEmpty, marketDanger: marketDanger);

    /// <summary>AD-197l: com <paramref name="reuse"/>, as relações da decisão reaproveitam a instância (o contexto sem rastro não sai
    /// da decisão).</summary>
    internal static DecisionContext Build(
        WorldState world, Npc npc, long tick, LazyRelationshipFacts? reuse, LlmRules? llmRules = null, double provisionTargetDays = 2.0,
        long foodUnitPrice = 0, bool shopperOut = false, bool foodStallKnownEmpty = false, DecisionContext? reuseContext = null,
        InnerLifeSnapshot? reuseInner = null, double marketDanger = 0)
    {
        var needs = new NeedsSnapshot(
            npc.HungerAt(tick),
            npc.ThirstAt(tick),
            npc.SleepAt(tick),
            npc.SocialAt(tick));

        var body = BuildBodySlice(world, npc);
        var household = BuildHouseholdSlice(world, npc);
        var memories = BuildMemorySlice(world, npc, needs, llmRules);
        var beliefs = BuildBeliefSlice(world, npc);
        var relationships = reuse?.Reset(world, npc.Id) ?? new LazyRelationshipFacts(world, npc.Id); // AD-197l: a da decisão sem rastro

        // mesma ordem de avaliação dos argumentos de antes (opportunities, previsões e obra leem o mundo)
        var powers = PowerOpportunityProvider.ApplicableTo(world, npc, tick);
        var personality = npc.Personality;
        var current = npc.CurrentAction;
        var previews = ForesightMechanic.PreviewsFor(world, npc.Id, tick);
        long wallet = npc.Wallet.Amount;
        var comfort = LivingWorld.Simulation.Objects.ObjectUse.ComfortOf(world, npc);
        var inner = BuildInnerLife(world, npc, tick, reuseInner);
        // AD-179: a obra que chama o diarista. AD-187: em float, que cabe na folga do fim do objeto (o double somava 8 bytes a
        // cada decisão do mundo, quase sempre para guardar zero)
        float siteOffer = (float)LivingWorld.Simulation.Cities.Streets.SiteWork.OfferFor(world, npc);
        bool canEarn = npc.Wallet.Amount >= 1 || CanEarn(world, npc); // só pesa sem moeda (IncomeNeed): o caminho comum não procura obra

        var (planHunger, planThirst) = PlanLines(world, npc);
        var culture = world.CultureModel; // #115: referências ao que já existe, nada alocado por decisão
        // #61: com fome, sede ou sono críticos a doutrina não pesa a mais: no extremo da faixa ela prendia na conversa quem caía de sono
        bool critical = Math.Min(needs.Sleep, Math.Min(needs.Hunger, needs.Thirst)) < 100 - BehaviorDecisionSystem.CriticalDeficit;
        var values = culture is null ? null
            : critical ? LivingWorld.Simulation.Cultures.CultureMechanic.ValuesOf(world, culture, npc)
            : LivingWorld.Simulation.Cultures.CultureMechanic.ActingValuesOf(world, culture, npc);
        var bias = LivingWorld.Simulation.Cognition.BiasMechanic.SnapshotOf(world, npc, tick, marketDanger); // #163

        // AD-197m: a decisão sem rastro reaproveita o mesmo contexto de NPC em NPC no tick
        var context = reuseContext is not null
            ? reuseContext.Reset(npc.Id, tick, needs, body, household, memories, beliefs, relationships, powers, personality, current, previews,
                wallet, provisionTargetDays, comfort, inner, foodUnitPrice, shopperOut, foodStallKnownEmpty, siteOffer, canEarn, planHunger, planThirst, values, culture, bias)
            : new DecisionContext(npc.Id, tick, needs, body, household, memories, beliefs, relationships, powers, personality, current, previews,
                wallet, provisionTargetDays, comfort, inner, foodUnitPrice, shopperOut, foodStallKnownEmpty, siteOffer, canEarn, planHunger, planThirst, values, culture, bias);
        context.LeavesMeal = household is not null && npc.Household is { } hid && SelfCare.LeavesForChild(world, world.FindHousehold(hid), npc, tick);
        return context;
    }

    /// <summary>#278: o fator de urgência do plano do dia sobre a fome e a sede (o nível abaixo do qual pesam agora; 0 = nada). Só quem tem catálogo de necessidades e plano paga: o mundo grande sai no primeiro teste.</summary>
    internal static (double Hunger, double Thirst) PlanLines(WorldState world, Npc npc)
    {
        if (npc.ExtraNeeds is null) return (0, 0);
        double hunger = 0, thirst = 0;
        var pressures = LivingWorld.Simulation.Objects.HomePlan.Pressures(world, npc, world.CurrentDate.TotalMilliseconds);
        for (int i = 0; i < pressures.Count; i++) // índice: o foreach sobre a interface aloca um enumerador por decisão
            if (pressures[i].Need == "hunger") hunger = pressures[i].Line; else if (pressures[i].Need == "thirst") thirst = pressures[i].Line;
        return (hunger, thirst);
    }

    /// <summary>AD-191 (2ª rodada): o trabalho pode render algo a quem decide — emprego, a obra em que é diarista ou a obra que o chama.
    /// Sem isso a vontade de ganhar o pão (<c>IncomeNeed</c>) puxava a criança órfã sem emprego para "trabalhar" parada em casa, acima
    /// da sede crítica com água na despensa (seed 39 da vila: morte de sede aos 9 anos).</summary>
    private static bool CanEarn(WorldState world, Npc npc) =>
        !world.NeedsRules.Psyche.IncomeNeedNeedsWork || npc.Employer is not null
        || (LivingWorld.Simulation.Cities.Streets.SiteWork.DestinationOf(world, npc) is not null
            && LivingWorld.Simulation.Invention.PrototypeBench.DestinationOf(world, npc) is null) // #196: a bancada não paga ninguém
        || LivingWorld.Simulation.Economy.Supply.Freight.OrderOf(world, npc.Id.Value) is not null // #179: a cidade o chamou para buscar o material
        || LivingWorld.Simulation.Cities.Streets.SiteWork.OfferFor(world, npc) > 0;

    /// <summary>Emoções e lembrança de fome do NPC; nulo quando não há nada que pese (sem alocar). AD-287 (#245): com
    /// <paramref name="reuse"/>, a instância da decisão sem rastro (não sai dela) é reescrita em vez de alocar outra.</summary>
    internal static InnerLifeSnapshot? BuildInnerLife(WorldState world, Npc npc, long tick, InnerLifeSnapshot? reuse = null)
    {
        // AD-139: os hormônios entram pelo mesmo caminho; nada a pesar, nada alocado
        var hormones = LivingWorld.Simulation.Population.Body.Endocrine.SnapshotOf(world, npc, tick);
        bool neutral = hormones == default;
        InnerLifeSnapshot? inner;
        if (npc.Psyche is null) inner = neutral ? null : reuse?.Reset(default, 0, hormones) ?? new InnerLifeSnapshot(default, 0, hormones);
        else
        {
            var mood = LivingWorld.Simulation.Cognition.PsycheMechanic.AffectOf(world, npc, tick);
            double famine = LivingWorld.Simulation.Cognition.PsycheMechanic.Strongest(
                world, npc, LivingWorld.Domain.Cognition.LifeEventKind.Famine, tick);
            inner = mood.IsCalm && famine <= 0 && neutral ? null : reuse?.Reset(mood, famine, hormones) ?? new InnerLifeSnapshot(mood, famine, hormones);
        }
        if (npc.InnerNeeds is not { Low: not 0 }) return inner;
        // #147: o que as necessidades de dentro baixas puxam (a mesma instância reaproveitada; com rastro, uma nova)
        var target = inner ?? reuse?.Reset(default, 0, hormones) ?? new InnerLifeSnapshot(default, 0, hormones);
        if (!InnerNeeds.FillPulls(world, npc, target.PullBuffer)) return inner;
        target.NeedPulls = target.PullBuffer;
        return target;
    }

    internal static BodySnapshot BuildBodySlice(WorldState world, Npc npc) =>
        new(
            npc.Height,
            npc.Weight,
            npc.MuscleMass,
            BodyMechanic.WorkCapacityMultiplier(world, npc),
            BodyMechanic.MovementCostMultiplier(world, npc));

    internal static HouseholdSnapshot? BuildHouseholdSlice(WorldState world, Npc npc)
    {
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { } h)
            return null;

        // Visões somente-leitura do próprio domicílio, sem copiar estoque e membros a cada decisão: o
        // contexto vive só durante a decisão (nada muta o domicílio entre montá-lo e usá-lo).
        return new HouseholdSnapshot(h.Id, h.Stock, h.Members);
    }

    /// <summary>#145: as memórias com tipo que mais pesam para a necessidade de agora, pelo índice de dono (sem ler texto).</summary>
    internal static IReadOnlyList<Knowledge> BuildMemorySlice(
        WorldState world, Npc npc, NeedsSnapshot needs, LlmRules? llmRules = null) =>
        LivingWorld.Simulation.Cognition.KnowledgeMechanic.Recall(world, npc.Id, needs, DefaultMemoryRecallCount, llmRules ?? LlmRules.Default);

    internal static IReadOnlyList<Knowledge> BuildBeliefSlice(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Cognition.Gossip.BeliefsWith(NpcBeliefQuery.KnowledgeOf(world, npc.Id), npc.Psyche); // #144: mais o que ela mesma viu ou ouviu

    internal static IReadOnlyList<RelationshipFact> BuildRelationshipSlice(WorldState world, Npc npc) =>
        KnownRelationshipsOf(world, npc.Id);

    /// <summary>Relações A→* já existentes (lazy) — nunca cria entrada nova a partir
    /// da decisão.</summary>
    private static IReadOnlyList<RelationshipFact> KnownRelationshipsOf(WorldState world, NpcId npcId) =>
        MaterializeKnownRelationships(world, npcId);

    internal static RelationshipFact[] MaterializeKnownRelationships(WorldState world, NpcId npcId)
    {
        if (world.Relationships.Count == 0)
            return [];

        // Índice por NPC (já ordenado por To): O(grau) por decisão, não O(relações do mundo).
        var targets = world.RelationshipTargetsOf(npcId);
        if (targets.Count == 0)
            return [];

        var facts = new RelationshipFact[targets.Count];
        for (int i = 0; i < facts.Length; i++)
        {
            var to = targets[i];
            var rel = world.Relationships[new RelationshipKey(npcId, to)];
            facts[i] = new RelationshipFact(
                to,
                (int)Math.Round(rel.Trust),
                (int)Math.Round(rel.Affection),
                (int)Math.Round(rel.Respect),
                (int)Math.Round(rel.Debt));
        }

        return facts;
    }
}
