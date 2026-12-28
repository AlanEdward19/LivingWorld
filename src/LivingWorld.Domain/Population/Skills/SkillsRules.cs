using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Skills;

/// <summary>Todo parâmetro numérico de habilidade, cenário-driven (R3) — nenhum
/// literal em C#, mesmo padrão de <see cref="NeedsRules"/>/<see cref="EconomyRules"/>: teto
/// compartilhado por todas as habilidades, taxa-base por fonte de ganho, o mapeamento de qual
/// habilidade cada profissão pratica, e qual id de habilidade conta como
/// "ensino" pro multiplicador de tutoria — antes um literal (<c>SkillType.Teaching</c>) em
/// <see cref="SkillTeachingSystem"/>, agora declarado aqui, mesmo padrão de
/// <see cref="SkillByProfession"/>.</summary>
public sealed record SkillsRules(
    bool Enabled,
    double Cap,
    IReadOnlyDictionary<SkillGainSource, double> BaseRateBySource,
    IReadOnlyDictionary<int, SkillType> SkillByProfession,
    SkillType TeachingSkill)
{
    public static Result<SkillsRules> Create(
        double cap,
        IReadOnlyDictionary<SkillGainSource, double> baseRateBySource,
        IReadOnlyDictionary<int, SkillType> skillByProfession,
        SkillType teachingSkill,
        bool enabled = true,
        SkillLearningRules? learning = null)
    {
        if (cap <= 0) return Result<SkillsRules>.Fail("Cap: deve ser > 0");

        foreach (var (source, rate) in baseRateBySource)
            if (rate < 0)
                return Result<SkillsRules>.Fail($"BaseRateBySource[{source}]: deve ser >= 0");

        if (skillByProfession.Count == 0)
            return Result<SkillsRules>.Fail("SkillByProfession: não pode ser vazio");

        return Result<SkillsRules>.Ok(new SkillsRules(enabled, cap, baseRateBySource, skillByProfession, teachingSkill)
        {
            Learning = learning ?? SkillLearningRules.Default,
        });
    }

    /// <summary>Idade, casa e uso (AD-132). Padrão: <see cref="SkillLearningRules.Default"/>; <see
    /// cref="SkillLearningRules.Ageless"/> reproduz o modelo sem idade.</summary>
    public SkillLearningRules Learning { get; init; } = SkillLearningRules.Default;

    /// <summary>Como o ofício nasce e quanto combinar com ele pesa (AD-136). Padrão: <see cref="VocationRules.Medieval"/>.</summary>
    public VocationRules Vocation { get; init; } = VocationRules.Medieval;

    /// <summary>#96: quão depressa se aprende cada habilidade própria do mundo, relativo às outras; ausente = 1. Nulo sem nenhuma.</summary>
    public IReadOnlyDictionary<int, double>? LearnRateBySkill { get; init; }

    /// <summary>#96: de que habilidades uma habilidade é feita; exercer a composta mantém as partes. Nulo sem nenhuma.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>>? PartsBySkill { get; init; }

    /// <summary>Quem exerce <paramref name="practiced"/> também mantém <paramref name="skill"/>: é ela ou uma das partes dela.</summary>
    public bool Keeps(SkillType? practiced, SkillType skill) =>
        practiced is { } own && (own == skill || (PartsBySkill is not null && PartsBySkill.TryGetValue(own.Id, out var parts) && parts.Contains(skill.Id)));

    /// <summary>As mesmas regras com mais um ofício e a habilidade que ele pratica. Ela não é manual (não cai com a velhice): as manuais
    /// seguem sendo as que já eram.</summary>
    public SkillsRules WithTrade(int profession, SkillType skill) => this with
    {
        SkillByProfession = new Dictionary<int, SkillType>(SkillByProfession) { [profession] = skill },
        Learning = Learning with { PhysicalSkillIds = Learning.PhysicalSkillIds ?? WorkSkills().Select(s => s.Id).ToArray() },
    };

    /// <summary>Habilidades de ofício: as praticadas por alguma profissão, em ordem de id (sem a de ensino).</summary>
    public SkillType[] WorkSkills() => SkillByProfession.Values
        .Where(s => s != TeachingSkill).Distinct().OrderBy(s => s.Id).ToArray();

    /// <summary>Habilidade manual (cai com a velhice): a lista declarada ou, sem ela, toda habilidade de ofício.</summary>
    public bool IsPhysical(SkillType skill) =>
        Learning.PhysicalSkillIds is { } ids ? ids.Contains(skill.Id) : skill != TeachingSkill && SkillByProfession.Values.Contains(skill);

    /// <summary>Ganho de habilidade para a fonte <paramref name="source"/>, combinando a curva
    /// pura de retornos decrescentes com o multiplicador de taxa genético — gene multiplica
    /// taxa, nunca valor (Assunção A1).</summary>
    public double Gain(double currentSkill, SkillGainSource source, double rateGene)
    {
        double baseRate = BaseRateBySource.TryGetValue(source, out var rate) ? rate : 0;
        return SkillCurve.Gain(currentSkill, Cap, baseRate) * rateGene;
    }

    /// <summary>O fator de aprendizado da habilidade (1 na que o mundo não declara).</summary>
    public double LearnRateOf(SkillType skill) => LearnRateBySkill?.GetValueOrDefault(skill.Id, 1.0) ?? 1.0;
}
