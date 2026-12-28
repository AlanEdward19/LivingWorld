using System.Text.Json.Nodes;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Simulation.Periods;

/// <summary>Tipo de regra de transformação de profissão: nascimento, fusão, divisão
/// ou desaparecimento em runtime — nunca literal de período em <c>src/</c>, só o dado do
/// cenário decide quando/quais.</summary>
public enum PeriodTransformationKind { Emerge, Merge, Split, Disappear }

/// <summary>Peso inicial de uma profissão no startpoint do período. Substitui o
/// sorteio uniforme de <see cref="PopulationCatalog.RollProfession"/> quando o período declara
/// viés — o motor só vê o id, nunca um nome (mesmo contrato de <see cref="ProfessionType"/>).
/// <see cref="Name"/> é opcional e puramente descritivo —
/// o motor nunca decide por ele, só armazena/devolve pra quem cadastrou o período nomear. #534: <see cref="NameFemale"/> é o nome
/// do ofício da mulher ("Lavradora", "Artesã"), escrito no período (nulo = o mesmo de <see cref="Name"/>). #646 (AD-414):
/// <see cref="Outfit"/> é o traje de quem exerce o ofício (índice de <see cref="Appearance.OutfitNames"/>): o criador de personagem veste
/// por ele a pessoa que não escolheu traje (nulo = o período não diz; o motor sorteia como antes). #96: <see cref="SkillId"/> é a habilidade
/// que o ofício pratica e <see cref="Profile"/> o que ele pede de quem o exerce (nulos = o que as regras base dizem).</summary>
public sealed record ProfessionBias(int ProfessionId, double Weight, string? Name = null, string? NameFemale = null, int? Outfit = null,
    int? SkillId = null, ProfessionProfile? Profile = null);

/// <summary>Peso inicial de uma habilidade no startpoint do período. Mesmo
/// contrato de <see cref="ProfessionBias"/> — id inteiro aberto, nenhum nome fechado no motor
/// (<see cref="SkillType"/> deixou de ser enum fechado). Ainda não aplicado
/// em runtime — só <see cref="ProfessionBias"/> influencia o sorteio hoje. <see
/// cref="Name"/> é opcional e puramente descritivo, mesma regra de <see
/// cref="ProfessionBias.Name"/>. #96: <see cref="Physical"/> = cai com a velhice; <see cref="LearnRate"/> = quão depressa se aprende.</summary>
public sealed record SkillBias(int SkillId, double Weight, string? Name = null, bool? Physical = null, double? LearnRate = null);

/// <summary>Regra declarada de evolução de profissão em runtime: cardinalidade de
/// origem/destino varia por <see cref="Kind"/> e é validada em <see cref="PeriodDynamicsLoader"/>.
/// Habilidades não entram aqui — <see cref="PeriodTransformationRule"/> só cobre profissão; uma
/// regra de transformação de habilidade seria a mesma forma com ids de habilidade em vez de
/// profissão, fora do escopo levantado até agora.</summary>
public sealed record PeriodTransformationRule(
    PeriodTransformationKind Kind,
    IReadOnlyList<int> SourceProfessionIds,
    IReadOnlyList<int> TargetProfessionIds,
    long? TriggerTick);

/// <summary>Startpoint dinâmico de um período: vieses de profissão/habilidade +
/// regras de transformação. Bloco <c>Dynamics</c> é opcional no cenário — ausência equivale a
/// "sem viés declarado, sem evolução de conteúdo", mesmo padrão optional-com-default-vazio de
/// <see cref="PopulationScenarioLoader"/> pra conjuntos de id.</summary>
public sealed record PeriodDynamicsData(
    IReadOnlyList<ProfessionBias> ProfessionBiases,
    IReadOnlyList<SkillBias> SkillBiases,
    IReadOnlyList<PeriodTransformationRule> TransformationRules)
{
    public static readonly PeriodDynamicsData Empty = new([], [], []);

    /// <summary>#96: os ofícios e habilidades com regra própria declarada; nulo quando o bloco só dá nomes e pesos (como antes).</summary>
    public TradeCatalog? OwnTrades()
    {
        var trades = ProfessionBiases.Where(b => b.SkillId is not null || b.Profile is not null)
            .Select(b => new TradeLink(b.ProfessionId, b.SkillId, b.Profile)).ToList();
        var linked = trades.Where(t => t.SkillId is not null).Select(t => t.SkillId!.Value).ToHashSet();
        var skills = SkillBiases.Where(b => b.Physical is not null || b.LearnRate is not null || linked.Contains(b.SkillId))
            .Select(b => new TradeSkill(b.SkillId, b.Physical, b.LearnRate)).ToList();
        return trades.Count == 0 && skills.Count == 0 ? null : new TradeCatalog(trades, skills);
    }

    /// <summary>#96: os nomes que o autor deu aos ofícios e habilidades próprios (só para a tela): o mundo personalizado não está no cadastro
    /// de períodos, de onde a tela lê os outros.</summary>
    public IEnumerable<(string Key, NameLabel Label)> OwnNames()
    {
        if (OwnTrades() is not { } own) yield break;
        foreach (var b in ProfessionBiases)
            if (b.Name is { Length: > 0 } name && own.Trades.Any(t => t.ProfessionId == b.ProfessionId))
                yield return (NameLabel.AuthoredKey($"trade:{b.ProfessionId}"), new(name, "scenario", b.NameFemale));
        foreach (var b in SkillBiases)
            if (b.Name is { Length: > 0 } name && own.Skills.Any(s => s.SkillId == b.SkillId))
                yield return (NameLabel.AuthoredKey($"skill:{b.SkillId}"), new(name, "scenario"));
    }
}

/// <summary>Carrega o bloco <c>Dynamics</c> de um cenário: mesmo padrão manual-parse
/// + <see cref="Result{T}"/> de <see cref="BehaviorScenarioLoader"/> — campo obrigatório ausente
/// ou regra estruturalmente inválida nomeia o campo/índice no erro. Checks referenciais entre
/// <see cref="PeriodDynamicsData"/> e os demais catálogos do período (ex.: id de profissão citado
/// numa regra mas ausente do <see cref="PopulationCatalog"/>) ficam para
/// <c>PeriodDefinitionValidator</c> — este loader só valida a forma do próprio bloco.</summary>
public static class PeriodDynamicsLoader
{
    public static Result<PeriodDynamicsData> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new System.Text.Json.JsonException("corpo vazio");
        }
        catch (System.Text.Json.JsonException ex)
        {
            return Result<PeriodDynamicsData>.Fail($"json: {ex.Message}");
        }

        if (root["Dynamics"] is null)
            return Result<PeriodDynamicsData>.Ok(PeriodDynamicsData.Empty);

        if (root["Dynamics"] is not JsonObject dynamics)
            return Result<PeriodDynamicsData>.Fail("Dynamics: campo inválido");

        var biasesResult = ParseProfessionBiases(dynamics);
        if (!biasesResult.IsSuccess)
            return Result<PeriodDynamicsData>.Fail(biasesResult.Error!);

        var skillBiasesResult = ParseSkillBiases(dynamics);
        if (!skillBiasesResult.IsSuccess)
            return Result<PeriodDynamicsData>.Fail(skillBiasesResult.Error!);

        var rulesResult = ParseTransformationRules(dynamics);
        if (!rulesResult.IsSuccess)
            return Result<PeriodDynamicsData>.Fail(rulesResult.Error!);

        return Result<PeriodDynamicsData>.Ok(new PeriodDynamicsData(
            biasesResult.Value!, skillBiasesResult.Value!, rulesResult.Value!));
    }

    private static Result<IReadOnlyList<ProfessionBias>> ParseProfessionBiases(JsonObject dynamics)
    {
        if (dynamics["ProfessionBiases"] is null)
            return Result<IReadOnlyList<ProfessionBias>>.Ok([]);

        if (dynamics["ProfessionBiases"] is not JsonArray array)
            return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases: campo inválido");

        var biases = new List<ProfessionBias>();
        foreach (var node in array)
        {
            if (node is not JsonObject item)
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[]: item inválido");
            if (!TryGetInt(item, "ProfessionId", out var professionId))
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].ProfessionId: campo obrigatório ausente ou inválido");
            if (biases.Any(b => b.ProfessionId == professionId))
                return Result<IReadOnlyList<ProfessionBias>>.Fail($"Dynamics.ProfessionBiases[].ProfessionId: {professionId} aparece duas vezes");
            if (!TryGetDouble(item, "Weight", out var weight))
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].Weight: campo obrigatório ausente ou inválido");
            if (weight <= 0)
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].Weight: deve ser maior que zero");
            if (!TryGetOptionalString(item, "Name", out var name))
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].Name: campo inválido");
            if (!TryGetOptionalString(item, "NameFemale", out var nameFemale))
                return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].NameFemale: campo inválido");
            if (CatalogName.Problem(name) is { } wrong)
                return Result<IReadOnlyList<ProfessionBias>>.Fail($"Dynamics.ProfessionBiases[].Name: {wrong}");
            if (CatalogName.Problem(nameFemale) is { } wrongFemale)
                return Result<IReadOnlyList<ProfessionBias>>.Fail($"Dynamics.ProfessionBiases[].NameFemale: {wrongFemale}");
            int? outfit = null;
            if (item["Outfit"] is not null)
            {
                if (!TryGetInt(item, "Outfit", out var dress) || dress < 0 || dress >= Appearance.OutfitCount)
                    return Result<IReadOnlyList<ProfessionBias>>.Fail($"Dynamics.ProfessionBiases[].Outfit: de 0 a {Appearance.OutfitCount - 1}");
                outfit = dress;
            }

            int? skillId = null;
            if (item["SkillId"] is not null)
            {
                if (!TryGetInt(item, "SkillId", out var practiced) || practiced < 0)
                    return Result<IReadOnlyList<ProfessionBias>>.Fail("Dynamics.ProfessionBiases[].SkillId: inteiro a partir de 0");
                skillId = practiced;
            }
            var profile = ParseProfile(item);
            if (!profile.IsSuccess) return Result<IReadOnlyList<ProfessionBias>>.Fail(profile.Error!);

            biases.Add(new ProfessionBias(professionId, weight, name, nameFemale, outfit, skillId, profile.Value));
        }

        return Result<IReadOnlyList<ProfessionBias>>.Ok(biases);
    }

    /// <summary>#96: <c>Profile: {"Openness": 0.8, "Ambition": 0.8, "Muscle": 1.2}</c>: o que o ofício pede, por traço (de -2 a 2; ausente = 0).</summary>
    private static Result<ProfessionProfile?> ParseProfile(JsonObject item)
    {
        if (item["Profile"] is null) return Result<ProfessionProfile?>.Ok(null);
        if (item["Profile"] is not JsonObject profile) return Result<ProfessionProfile?>.Fail("Dynamics.ProfessionBiases[].Profile: campo inválido");
        var weights = new double[ProfileTraits.Length];
        double muscle = 0;
        foreach (var (key, _) in profile)
        {
            int trait = Array.IndexOf(ProfileTraits, key);
            if ((trait < 0 && key != "Muscle") || !TryGetDouble(profile, key, out var weight) || !(weight is >= -2 and <= 2))
                return Result<ProfessionProfile?>.Fail($"Dynamics.ProfessionBiases[].Profile.{key}: número de -2 a 2 para {string.Join(", ", ProfileTraits)} ou Muscle");
            if (trait < 0) muscle = weight; else weights[trait] = weight;
        }
        return Result<ProfessionProfile?>.Ok(new ProfessionProfile(weights, muscle));
    }

    /// <summary>Os traços na ordem de <see cref="ProfessionProfile.TraitWeights"/>.</summary>
    public static readonly string[] ProfileTraits =
    [
        nameof(Personality.Extroversion), nameof(Personality.Agreeableness), nameof(Personality.Conscientiousness), nameof(Personality.EmotionalStability),
        nameof(Personality.Openness), nameof(Personality.Ambition), nameof(Personality.Loyalty), nameof(Personality.Altruism),
        nameof(Personality.Impulsivity), nameof(Personality.RiskAversion),
    ];

    private static Result<IReadOnlyList<SkillBias>> ParseSkillBiases(JsonObject dynamics)
    {
        if (dynamics["SkillBiases"] is null)
            return Result<IReadOnlyList<SkillBias>>.Ok([]);

        if (dynamics["SkillBiases"] is not JsonArray array)
            return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases: campo inválido");

        var biases = new List<SkillBias>();
        foreach (var node in array)
        {
            if (node is not JsonObject item)
                return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[]: item inválido");
            if (!TryGetInt(item, "SkillId", out var skillId))
                return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].SkillId: campo obrigatório ausente ou inválido");
            if (!TryGetDouble(item, "Weight", out var weight))
                return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].Weight: campo obrigatório ausente ou inválido");
            if (weight <= 0)
                return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].Weight: deve ser maior que zero");
            if (!TryGetOptionalString(item, "Name", out var name))
                return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].Name: campo inválido");
            if (CatalogName.Problem(name) is { } wrong)
                return Result<IReadOnlyList<SkillBias>>.Fail($"Dynamics.SkillBiases[].Name: {wrong}");

            bool? physical = null;
            if (item["Physical"] is { } physicalNode)
            {
                if (physicalNode is not JsonValue pv || !pv.TryGetValue(out bool isPhysical))
                    return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].Physical: verdadeiro ou falso");
                physical = isPhysical;
            }
            double? learnRate = null;
            if (item["LearnRate"] is not null)
            {
                if (!TryGetDouble(item, "LearnRate", out var rate)) return Result<IReadOnlyList<SkillBias>>.Fail("Dynamics.SkillBiases[].LearnRate: número de 0.1 a 3");
                learnRate = rate;
            }

            biases.Add(new SkillBias(skillId, weight, name, physical, learnRate));
        }

        return Result<IReadOnlyList<SkillBias>>.Ok(biases);
    }

    private static Result<IReadOnlyList<PeriodTransformationRule>> ParseTransformationRules(JsonObject dynamics)
    {
        if (dynamics["TransformationRules"] is null)
            return Result<IReadOnlyList<PeriodTransformationRule>>.Ok([]);

        if (dynamics["TransformationRules"] is not JsonArray array)
            return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules: campo inválido");

        var rules = new List<PeriodTransformationRule>();
        foreach (var node in array)
        {
            if (node is not JsonObject item)
                return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[]: item inválido");
            if (item["Kind"] is not JsonValue kindNode || !kindNode.TryGetValue<string>(out var kindText)
                || !Enum.TryParse<PeriodTransformationKind>(kindText, out var kind))
                return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[].Kind: campo obrigatório ausente ou inválido");

            if (!TryGetIntArray(item, "SourceProfessionIds", out var sources))
                return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[].SourceProfessionIds: campo inválido");
            if (!TryGetIntArray(item, "TargetProfessionIds", out var targets))
                return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[].TargetProfessionIds: campo inválido");

            long? triggerTick = null;
            if (item["TriggerTick"] is JsonValue triggerNode)
            {
                if (!triggerNode.TryGetValue<long>(out var trigger))
                    return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[].TriggerTick: valor inválido");
                if (trigger < 0)
                    return Result<IReadOnlyList<PeriodTransformationRule>>.Fail("Dynamics.TransformationRules[].TriggerTick: deve ser maior ou igual a zero");
                triggerTick = trigger;
            }

            var cardinalityError = ValidateCardinality(kind, sources, targets);
            if (cardinalityError is not null)
                return Result<IReadOnlyList<PeriodTransformationRule>>.Fail(cardinalityError);

            rules.Add(new PeriodTransformationRule(kind, sources, targets, triggerTick));
        }

        return Result<IReadOnlyList<PeriodTransformationRule>>.Ok(rules);
    }

    /// <summary>#162: a mesma conferência para as mudanças declaradas em <c>Rules.Period</c>; nulo = tudo certo.</summary>
    internal static string? WrongRule(IReadOnlyList<PeriodTransformationRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.TriggerTick < 0) return "Dynamics.TransformationRules[].TriggerTick: deve ser maior ou igual a zero";
            if (ValidateCardinality(rule.Kind, rule.SourceProfessionIds ?? [], rule.TargetProfessionIds ?? []) is { } wrong) return wrong;
            if (rule.SourceProfessionIds is null || rule.TargetProfessionIds is null) return "Dynamics.TransformationRules[]: SourceProfessionIds e TargetProfessionIds são obrigatórios";
        }

        return null;
    }

    private static string? ValidateCardinality(PeriodTransformationKind kind, IReadOnlyList<int> sources, IReadOnlyList<int> targets) => kind switch
    {
        PeriodTransformationKind.Emerge when sources.Count != 0 || targets.Count != 1 =>
            "Dynamics.TransformationRules[]: Emerge exige SourceProfessionIds vazio e exatamente 1 TargetProfessionIds",
        PeriodTransformationKind.Disappear when targets.Count != 0 || sources.Count != 1 =>
            "Dynamics.TransformationRules[]: Disappear exige TargetProfessionIds vazio e exatamente 1 SourceProfessionIds",
        PeriodTransformationKind.Merge when sources.Count < 2 || targets.Count != 1 =>
            "Dynamics.TransformationRules[]: Merge exige 2+ SourceProfessionIds e exatamente 1 TargetProfessionIds",
        PeriodTransformationKind.Split when sources.Count != 1 || targets.Count < 2 =>
            "Dynamics.TransformationRules[]: Split exige exatamente 1 SourceProfessionIds e 2+ TargetProfessionIds",
        _ => null,
    };

    private static bool TryGetInt(JsonObject root, string field, out int value)
    {
        value = 0;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetDouble(JsonObject root, string field, out double value)
    {
        value = 0;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetOptionalString(JsonObject root, string field, out string? value)
    {
        value = null;
        if (root[field] is null) return true;
        return root[field] is JsonValue v && v.TryGetValue(out value);
    }

    private static bool TryGetIntArray(JsonObject root, string field, out List<int> value)
    {
        value = [];
        if (root[field] is null) return true;
        if (root[field] is not JsonArray array) return false;
        foreach (var node in array)
        {
            if (node is not JsonValue v || !v.TryGetValue<int>(out var id)) return false;
            value.Add(id);
        }
        return true;
    }
}
