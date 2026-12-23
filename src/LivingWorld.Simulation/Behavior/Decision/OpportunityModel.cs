using LivingWorld.Domain.Cognition;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>Deriva oportunidades conhecidas a partir do snapshot de decisão — nunca inventa
/// opções que o NPC não conhece via beliefs/memórias/relações/powers já no contexto.</summary>
public static class OpportunityModel
{
    public const string FoodAtMarket = "FoodAtMarket";
    public const string NearbyJob = "NearbyJob";
    public const string PotentialPartner = "PotentialPartner";
    public const string ExtraordinaryCapability = "ExtraordinaryCapability";

    private const int PartnerAffectionMin = 55;
    private const int PartnerTrustMin = 50;

    /// <summary>Função pura: só emite oportunidades ancoradas em conhecimento já presente
    /// no <see cref="DecisionContext"/> (beliefs, memories, relationships, PowerOpportunities).</summary>
    public static IReadOnlyList<Opportunity> DeriveOpportunities(DecisionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var result = new List<Opportunity>(4);

        if (TryFoodAtMarket(ctx, out var food))
            result.Add(food);

        if (TryNearbyJob(ctx, out var job))
            result.Add(job);

        if (TryPotentialPartner(ctx, out var partner))
            result.Add(partner);

        if (ctx.PowerOpportunities.Count > 0)
        {
            var top = ctx.PowerOpportunities[0];
            result.Add(new Opportunity(
                ExtraordinaryCapability,
                Attractiveness: 50 + Math.Max(0, 30 - (double)top.EstimatedCost * 10 - top.EstimatedRisk * 20),
                Detail: top.MechanicToken));
        }

        return result;
    }

    private static bool TryFoodAtMarket(DecisionContext ctx, out Opportunity opportunity)
    {
        // Conhece um mercado com comida; a escassez que ele crê deixa a oportunidade mais atraente.
        if (Knows(ctx, KnowledgeKind.FoodMarket))
        {
            double attract = (Knows(ctx, KnowledgeKind.Scarcity) ? 50 : 40) + Deficit(ctx.Needs.Hunger) * 0.4;
            opportunity = new Opportunity(FoodAtMarket, Math.Clamp(attract, 0, 100), Detail: "known-market");
            return true;
        }

        opportunity = null!;
        return false;
    }

    private static bool TryNearbyJob(DecisionContext ctx, out Opportunity opportunity)
    {
        if (Knows(ctx, KnowledgeKind.JobOpening))
        {
            double attract = 35 + ctx.Personality.Ambition * 0.4;
            opportunity = new Opportunity(NearbyJob, Math.Clamp(attract, 0, 100), Detail: "known-job");
            return true;
        }

        opportunity = null!;
        return false;
    }

    private static bool TryPotentialPartner(DecisionContext ctx, out Opportunity opportunity)
    {
        RelationshipFact? best = null;
        int bestScore = 0;
        foreach (var rel in ctx.KnownRelationships)
        {
            if (rel.Affection < PartnerAffectionMin && rel.Trust < PartnerTrustMin)
                continue;
            int score = Math.Max(rel.Affection, rel.Trust);
            if (score > bestScore)
            {
                bestScore = score;
                best = rel;
            }
        }

        if (best is not { } partner)
        {
            opportunity = null!;
            return false;
        }

        opportunity = new Opportunity(
            PotentialPartner,
            Attractiveness: bestScore,
            Detail: partner.With.Value.ToString());
        return true;
    }

    /// <summary>#145: pelo tipo, na memória ou na crença; o texto não chega aqui.</summary>
    private static bool Knows(DecisionContext ctx, KnowledgeKind kind)
    {
        foreach (var belief in ctx.RelevantBeliefs)
            if (belief.Kind == kind) return true;
        foreach (var memory in ctx.RelevantMemories)
            if (memory.Kind == kind) return true;
        return false;
    }

    private static int Deficit(int need) => Math.Max(0, 100 - need);
}
