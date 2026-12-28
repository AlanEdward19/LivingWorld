using LivingWorld.Domain.Population.Skills;

namespace LivingWorld.Domain.Population.Trades;

/// <summary>A habilidade que um ofício do mundo pratica e o que ele pede de quem o exerce (#96). Campo nulo = o que as regras base já
/// dizem para aquele ofício.</summary>
public sealed record TradeLink(int ProfessionId, int? SkillId = null, ProfessionProfile? Profile = null);

/// <summary>Uma habilidade do mundo (#96): <paramref name="Physical"/> = cai com a velhice (nulo = como toda habilidade de ofício);
/// <paramref name="LearnRate"/> = quão depressa se aprende, relativo às outras (nulo = 1); <paramref name="Parts"/> = as habilidades de
/// que ela é feita: quem a exerce não as perde por desuso.</summary>
public sealed record TradeSkill(int SkillId, bool? Physical = null, double? LearnRate = null, IReadOnlyList<int>? Parts = null);

/// <summary>Ofícios e habilidades próprios deste mundo (#96): os que o autor declarou em <c>Dynamics</c> e os que nasceram nele. É uma
/// camada sobre as regras base; mundo sem nenhum não tem catálogo (nulo: fora do snapshot e do hash).</summary>
public sealed record TradeCatalog(IReadOnlyList<TradeLink> Trades, IReadOnlyList<TradeSkill> Skills)
{
    /// <summary>As regras de habilidade deste mundo: a base com os ofícios e habilidades próprios por cima.</summary>
    public SkillsRules Over(SkillsRules basis)
    {
        var skillByTrade = new Dictionary<int, SkillType>(basis.SkillByProfession);
        var profiles = new Dictionary<int, ProfessionProfile>(basis.Vocation.Profiles);
        foreach (var trade in Trades)
        {
            if (trade.SkillId is { } skill) skillByTrade[trade.ProfessionId] = new SkillType(skill);
            if (trade.Profile is { } profile) profiles[trade.ProfessionId] = profile;
        }

        var merged = basis with { SkillByProfession = skillByTrade, Vocation = basis.Vocation with { Profiles = profiles } };
        if (Skills.Any(s => s.Physical is not null))
        {
            var declared = Skills.Where(s => s.Physical is not null).ToDictionary(s => s.SkillId, s => s.Physical!.Value);
            var body = merged.WorkSkills().Where(s => declared.TryGetValue(s.Id, out bool physical) ? physical : merged.IsPhysical(s));
            merged = merged with { Learning = merged.Learning with { PhysicalSkillIds = [.. body.Select(s => s.Id)] } };
        }

        var pace = Skills.Where(s => s.LearnRate is not null).ToDictionary(s => s.SkillId, s => s.LearnRate!.Value);
        var parts = Skills.Where(s => s.Parts is { Count: > 0 }).ToDictionary(s => s.SkillId, s => s.Parts!);
        return merged with { LearnRateBySkill = pace.Count > 0 ? pace : null, PartsBySkill = parts.Count > 0 ? parts : null };
    }

    public TradeCatalog With(TradeLink trade, TradeSkill skill) => new([.. Trades, trade], [.. Skills, skill]);

    /// <summary>O primeiro erro, com o campo (nulo = válido).</summary>
    public string? Validate()
    {
        foreach (var skill in Skills)
            if (skill.LearnRate is { } rate && !(rate is >= 0.1 and <= 3)) return $"Dynamics.SkillBiases[].LearnRate: habilidade {skill.SkillId} de 0.1 a 3";
        foreach (var trade in Trades)
        {
            if (trade.SkillId is { } skill && Skills.All(s => s.SkillId != skill))
                return $"Dynamics.ProfessionBiases[].SkillId: habilidade {skill} (ofício {trade.ProfessionId}) não está em Dynamics.SkillBiases";
            if (trade.Profile is { } p && (p.MuscleWeight is not (>= -2 and <= 2) || p.TraitWeights.Any(w => w is not (>= -2 and <= 2))))
                return $"Dynamics.ProfessionBiases[].Profile: pesos do ofício {trade.ProfessionId} de -2 a 2";
        }
        return null;
    }
}
