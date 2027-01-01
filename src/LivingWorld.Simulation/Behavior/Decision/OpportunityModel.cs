using LivingWorld.Domain.Cognition;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>Deriva oportunidades conhecidas a partir do snapshot de decisão — nunca inventa
/// opções que o NPC não conhece via beliefs/memórias/relações/powers já no contexto.</summary>
public static class OpportunityModel
{
    public const string PotentialPartner = "PotentialPartner";
    public const string ExtraordinaryCapability = "ExtraordinaryCapability";

    private const int PartnerAffectionMin = 55;
    private const int PartnerTrustMin = 50;

    /// <summary>Função pura: só emite oportunidades ancoradas em conhecimento já presente
    /// no <see cref="DecisionContext"/> (relationships, PowerOpportunities).</summary>
    public static IReadOnlyList<Opportunity> DeriveOpportunities(DecisionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var result = new List<Opportunity>(2);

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

}
