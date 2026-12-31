using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Family;

/// <summary>Todo peso/limiar/duração/flag de Relações e Famílias, cenário-driven (R3)
/// — nenhum literal em C#, mesmo padrão de <see cref="NeedsRules"/>/<see cref="EconomyRules"/>/
/// <see cref="SkillsRules"/>.</summary>
public sealed record FamilyRules(
    IReadOnlyDictionary<(RelationshipEventType Type, RelationshipAxis Axis), double> RelationshipDeltas,
    double DecayPerDay,
    int ContactLossThresholdDays,
    double NeutralAxisValue,
    IReadOnlyDictionary<AttractionFactor, double> AttractionWeights,
    double CourtshipThreshold,
    int CourtshipDurationDays,
    IReadOnlyDictionary<int, long> MarriageInitialStock,
    int ConceptionHealthFloor,
    double ConceptionRelationshipFloor,
    IReadOnlyDictionary<int, long> ConceptionResourceFloor,
    double MaternalDeathRisk,
    double InfantDeathRisk,
    double VitalityMotherWeight,
    double VitalityFatherWeight,
    double VitalityMutationStdDev,
    double VitalityMortalityWeight,
    double UpbringingWealthWeight,
    bool EnvironmentalWealthChannelEnabled,
    bool NeutralDriftEnabled,
    bool VitalityMortalitySelectionEnabled,
    int MaxCohabitationGroupSize = int.MaxValue,
    double PersonalityHeritability = 0.0,
    SocialBondRules? Bonds = null)
{
    /// <summary>Ponto médio do eixo de <see cref="Relationship"/>/<c>Vitality</c>/<c>Upbringing</c>
    /// (escala <c>[0,100]</c>) usado como centro das fórmulas de <see cref="EffectiveVitalityMultiplier"/>
    /// e <see cref="ApplyUpbringingWeight"/> — constante de algoritmo, não conteúdo de cenário
    /// (mesmo espírito de <see cref="RateGene"/>.Spread).</summary>
    private const double MidpointValue = 50.0;

    /// <summary>Vida conjugal (AD-136): desgaste, traição, separação, luto e tabu de parentesco. Padrão: <see
    /// cref="UnionRules.Medieval"/>; snapshot sem o campo abre com ele.</summary>
    public UnionRules Unions { get; init; } = UnionRules.Medieval;

    /// <summary>O que o nome faz (AD-178): xará e linhagem na ajuda, no luto, no legado, no namoro e na fama. Padrão ligado;
    /// snapshot sem o campo abre com ele.</summary>
    public NameBondRules Names { get; init; } = NameBondRules.Default;

    /// <summary>AD-182 (08c item 151): com o ciclo hormonal ligado, a fome que impede a concepção é a do corpo da mulher (amenorreia da
    /// subnutrição, <c>Endocrine</c>), não a despensa do dia: o piso de comida em casa (<see cref="ConceptionResourceFloor"/>) deixa de
    /// valer. Antes a casa que mandava comida a parente (AD-166) ficava abaixo de 5 unidades no fechamento do mês e o casal não
    /// concebia (natalidade 0,988×). Falso = o de antes (o piso vale sempre).</summary>
    public bool ConceptionFloorReadsBody { get; init; } = true;

    /// <summary>Freios preventivos da pressão da população (AD-145). Nulo = desligado (padrão; omitido do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PopulationPressureRules? Pressure { get; init; }

    /// <summary>A criança pequena e quem cuida dela (#201). Nulo = desligado (omitido do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SmallChildRules? SmallChild { get; init; }

    /// <summary>Costume do casamento por cultura (#192): idade usual, casa e renda, dote e serviço antes de casar. Nulo =
    /// desligado (omitido do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MarriageCustomRules? Marriage { get; init; }

    /// <summary>Criação fora de casa, pai social, endogamia, abandono e fundação (#173). Nulo = desligado (omitido do snapshot e do
    /// hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public KinRules? Kin { get; init; }

    /// <summary>A paciência de quem espera o casamento (#1186). Nulo = o padrão (<see cref="EngagementRules.Default"/>), que não é gravado.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EngagementRules? Engagement { get; init; }

    /// <summary>Gestação, resguardo e velhice na rotina da casa (#151). Nulo = desligado (padrão; omitido do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HouseholdCareRules? Care { get; init; }

    public static Result<FamilyRules> Create(
        IReadOnlyDictionary<(RelationshipEventType Type, RelationshipAxis Axis), double> relationshipDeltas,
        double decayPerDay,
        int contactLossThresholdDays,
        double neutralAxisValue,
        IReadOnlyDictionary<AttractionFactor, double> attractionWeights,
        double courtshipThreshold,
        int courtshipDurationDays,
        IReadOnlyDictionary<int, long> marriageInitialStock,
        int conceptionHealthFloor,
        double conceptionRelationshipFloor,
        IReadOnlyDictionary<int, long> conceptionResourceFloor,
        double maternalDeathRisk,
        double infantDeathRisk,
        double vitalityMotherWeight,
        double vitalityFatherWeight,
        double vitalityMutationStdDev,
        double vitalityMortalityWeight,
        double upbringingWealthWeight,
        bool environmentalWealthChannelEnabled,
        bool neutralDriftEnabled,
        bool vitalityMortalitySelectionEnabled,
        int maxCohabitationGroupSize = int.MaxValue,
        double personalityHeritability = 0.0,
        SocialBondRules? bonds = null)
    {
        foreach (var type in Enum.GetValues<RelationshipEventType>())
            foreach (var axis in Enum.GetValues<RelationshipAxis>())
                if (!relationshipDeltas.ContainsKey((type, axis)))
                    return Result<FamilyRules>.Fail(
                        $"RelationshipDeltas[{type},{axis}]: ausente — deltas devem cobrir todo (EventType,Axis)");

        if (decayPerDay < 0)
            return Result<FamilyRules>.Fail("DecayPerDay: deve ser >= 0");
        if (contactLossThresholdDays <= 0)
            return Result<FamilyRules>.Fail("ContactLossThresholdDays: deve ser > 0");
        if (neutralAxisValue is < 0 or > 100)
            return Result<FamilyRules>.Fail("NeutralAxisValue: fora de [0,100]");
        if (courtshipThreshold < 0)
            return Result<FamilyRules>.Fail("CourtshipThreshold: deve ser >= 0");
        if (courtshipDurationDays <= 0)
            return Result<FamilyRules>.Fail("CourtshipDurationDays: deve ser > 0");

        foreach (var (resource, stock) in marriageInitialStock)
            if (stock < 0)
                return Result<FamilyRules>.Fail($"MarriageInitialStock[{resource}]: deve ser >= 0");

        if (conceptionHealthFloor is < 0 or > 100)
            return Result<FamilyRules>.Fail("ConceptionHealthFloor: fora de [0,100]");
        if (conceptionRelationshipFloor is < 0 or > 100)
            return Result<FamilyRules>.Fail("ConceptionRelationshipFloor: fora de [0,100]");

        foreach (var (resource, floor) in conceptionResourceFloor)
            if (floor < 0)
                return Result<FamilyRules>.Fail($"ConceptionResourceFloor[{resource}]: deve ser >= 0");

        if (maternalDeathRisk is < 0 or > 1)
            return Result<FamilyRules>.Fail("MaternalDeathRisk: fora de [0,1]");
        if (infantDeathRisk is < 0 or > 1)
            return Result<FamilyRules>.Fail("InfantDeathRisk: fora de [0,1]");

        if (vitalityMotherWeight < 0)
            return Result<FamilyRules>.Fail("VitalityMotherWeight: deve ser >= 0");
        if (vitalityFatherWeight < 0)
            return Result<FamilyRules>.Fail("VitalityFatherWeight: deve ser >= 0");

        // Soma não precisa ser exatamente 1.0 (clamp documentado do próprio Inherit cobre o
        // resto) — mas soma zero/negativa ou desproporcional (> 2x um blend normal) não é
        // sensata para uma média ponderada de dois pais.
        double weightSum = vitalityMotherWeight + vitalityFatherWeight;
        if (weightSum is <= 0 or > 2)
            return Result<FamilyRules>.Fail("VitalityMotherWeight + VitalityFatherWeight: soma fora de (0,2]");

        if (vitalityMutationStdDev < 0)
            return Result<FamilyRules>.Fail("VitalityMutationStdDev: deve ser >= 0");
        if (vitalityMortalityWeight < 0)
            return Result<FamilyRules>.Fail("VitalityMortalityWeight: deve ser >= 0");
        if (upbringingWealthWeight < 0)
            return Result<FamilyRules>.Fail("UpbringingWealthWeight: deve ser >= 0");
        if (maxCohabitationGroupSize <= 0)
            return Result<FamilyRules>.Fail("MaxCohabitationGroupSize: deve ser > 0");

        if (!(personalityHeritability >= 0 && personalityHeritability <= 1))
            return Result<FamilyRules>.Fail("PersonalityHeritability: deve estar entre 0 e 1");

        if (bonds?.Validate() is { } bondsError)
            return Result<FamilyRules>.Fail(bondsError);

        return Result<FamilyRules>.Ok(new FamilyRules(
            relationshipDeltas, decayPerDay, contactLossThresholdDays, neutralAxisValue, attractionWeights,
            courtshipThreshold, courtshipDurationDays, marriageInitialStock, conceptionHealthFloor,
            conceptionRelationshipFloor, conceptionResourceFloor, maternalDeathRisk, infantDeathRisk,
            vitalityMotherWeight, vitalityFatherWeight, vitalityMutationStdDev, vitalityMortalityWeight,
            upbringingWealthWeight, environmentalWealthChannelEnabled, neutralDriftEnabled,
            vitalityMortalitySelectionEnabled, maxCohabitationGroupSize, personalityHeritability, bonds));
    }

    /// <summary>Delta declarado para o par (evento, eixo). Sem entrada correspondente
    /// (não deveria acontecer após <see cref="Create"/> validar cobertura total), devolve 0.</summary>
    public double RelationshipEventDelta(RelationshipEventType type, RelationshipAxis axis) =>
        RelationshipDeltas.TryGetValue((type, axis), out var delta) ? delta : 0.0;

    /// <summary>Peso declarado do fator de atração; fator sem declaração no cenário pesa 0
    /// (mesmo espírito de <see cref="SkillsRules.Gain"/> com fonte sem taxa declarada).</summary>
    /// <summary>Acrescenta o peso de <see cref="AttractionFactor.Appearance"/>. Cenário sem nenhum peso de atração
    /// declarado (cortejo desligado) fica como está, senão ligar aparência ligaria o cortejo.</summary>
    public FamilyRules WithAppearanceAttraction(double weight) =>
        AttractionWeights.Count == 0 || weight <= 0
            ? this
            : this with { AttractionWeights = new Dictionary<AttractionFactor, double>(AttractionWeights) { [AttractionFactor.Appearance] = weight } };

    public double AttractionWeight(AttractionFactor factor) =>
        AttractionWeights.TryGetValue(factor, out var weight) ? weight : 0.0;

    /// <summary>Multiplicador de mortalidade a partir de <c>Vitality</c> — <c>Vitality</c> acima
    /// do meio da escala reduz o multiplicador, abaixo aumenta; nunca produz saída negativa
    /// (Error Handling do design). Chamado por <c>MortalitySystem</c>
    /// quando <see cref="VitalityMortalitySelectionEnabled"/> é verdadeiro; com a flag
    /// desligada, <c>MortalitySystem</c> passa <c>1.0</c> direto sem chamar este método (split
    /// de <see cref="NeutralDriftEnabled"/>, que hoje controla só escolha de parceiro).</summary>
    public double EffectiveVitalityMultiplier(double vitality)
    {
        double centered = (MidpointValue - vitality) / MidpointValue;
        double multiplier = 1.0 + centered * VitalityMortalityWeight;
        return Math.Max(multiplier, 0.0);
    }

    /// <summary>Aplica o peso do canal ambiental (<c>Upbringing</c>) ao salário — sem-op
    /// se <see cref="EnvironmentalWealthChannelEnabled"/> for falso. <paramref name="upbringing"/>
    /// é clampado a <c>[0,100]</c> antes de aplicar o peso, defesa contra valor fora de faixa
    /// (Error Handling do design) — <c>Upbringing</c> acima do meio da escala paga mais, abaixo
    /// paga menos, nunca produz fator negativo.</summary>
    public double ApplyUpbringingWeight(double wage, double upbringing)
    {
        if (!EnvironmentalWealthChannelEnabled)
            return wage;

        double clampedUpbringing = Math.Clamp(upbringing, 0.0, 100.0);
        double factor = 1.0 + UpbringingWealthWeight * (clampedUpbringing - MidpointValue) / MidpointValue;
        return wage * Math.Max(factor, 0.0);
    }

    /// <summary>Default de <see cref="WorldState"/> para cenário/teste que ainda não declara
    /// família — mesmo espírito de <see cref="EconomyRules.Disabled"/>: todo delta/peso em
    /// zero, faixas mínimas válidas (satisfazem <see cref="Create"/> sem precisar chamá-lo aqui,
    /// mesmo atalho de construção direta do record que <c>EconomyRules.Disabled</c> usa). Nunca
    /// usado por um cenário real (todo cenário de família chama <see cref="Create"/> com valores
    /// dele).</summary>
    public static readonly FamilyRules Disabled = new(
        RelationshipDeltas: Enum.GetValues<RelationshipEventType>()
            .SelectMany(type => Enum.GetValues<RelationshipAxis>().Select(axis => ((type, axis), 0.0)))
            .ToDictionary(pair => pair.Item1, pair => pair.Item2),
        DecayPerDay: 0.0,
        ContactLossThresholdDays: 1,
        NeutralAxisValue: MidpointValue,
        AttractionWeights: new Dictionary<AttractionFactor, double>(),
        CourtshipThreshold: 0.0,
        CourtshipDurationDays: 1,
        MarriageInitialStock: new Dictionary<int, long>(),
        ConceptionHealthFloor: 0,
        ConceptionRelationshipFloor: 0.0,
        ConceptionResourceFloor: new Dictionary<int, long>(),
        MaternalDeathRisk: 0.0,
        InfantDeathRisk: 0.0,
        VitalityMotherWeight: 0.5,
        VitalityFatherWeight: 0.5,
        VitalityMutationStdDev: 0.0,
        VitalityMortalityWeight: 0.0,
        UpbringingWealthWeight: 0.0,
        EnvironmentalWealthChannelEnabled: false,
        NeutralDriftEnabled: false,
        VitalityMortalitySelectionEnabled: true)
    {
        Unions = UnionRules.Disabled,
        Names = NameBondRules.Off,
    };
}
