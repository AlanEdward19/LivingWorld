using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Behavior;

/// <summary>Todo parâmetro numérico do utility AI e das necessidades,
/// cenário-driven — nenhum literal em C# (R3), mesmo padrão de
/// <see cref="PopulationRules"/>.</summary>
public sealed record NeedsRules(
    double HungerDecayPerHour,
    double ThirstDecayPerHour,
    double SleepDecayPerHour,
    double SocialDecayPerHour,
    int UrgencyThreshold,
    int MaxActionSelectionSteps,
    bool HysteresisEnabled,
    double ContinuityBonus,
    double HomelessSleepEfficiency,
    double StarvationSurvivalHours = 0)
{
    /// <summary>#269: o déficit de fome (100 − nível) em que, em casa e sem urgência, a pessoa vai comer (a hora da refeição). 0 = o padrão do motor
    /// (<see cref="DefaultMealTimeDeficit"/>, um pouco antes da urgência); o cenário declara o dele (<c>MealTimeDeficit</c>) para pedir comida de 4 em 4 ou 6 em 6 h.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MealDeficit { get; init; }

    /// <summary>#270: pontos de sono que sobem por hora enquanto a pessoa dorme (a barra sobe aos poucos, não de uma vez ao acordar). 0 = o jeito antigo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepRecoverPerHour { get; init; }

    /// <summary>#288: a curva da noite. Pares [pontos que faltam para descansar, horas de sono para recuperá-los], crescentes: a noite de quem se deita mais cansado é mais longa, mas não na proporção do que falta
    /// (o sono fundo do começo da noite recupera mais depressa; o fim da noite, leve, devagar). A taxa da noite é o que falta dividido pelas horas da curva. Nulo = a taxa linear <see cref="SleepRecoverPerHour"/> (o jeito antigo).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double[][]? SleepNightHours { get; init; }

    /// <summary>#288: as horas de sono que a curva dá para recuperar <paramref name="missing"/> pontos (interpolação linear entre os pares; além do último, a inclinação do último trecho). Sem curva, o que falta dividido pela taxa linear.</summary>
    public double SleepHoursFor(double missing)
    {
        if (missing <= 0) return 0;
        if (SleepNightHours is not { Length: > 1 } curve) return SleepRecoverPerHour > 0 ? missing / SleepRecoverPerHour : 0;
        for (int i = 1; i < curve.Length; i++)
            if (missing <= curve[i][0] || i == curve.Length - 1)
            {
                double x0 = curve[i - 1][0], y0 = curve[i - 1][1], x1 = curve[i][0], y1 = curve[i][1];
                return Math.Max(0, y0 + (missing - x0) * (y1 - y0) / (x1 - x0));
            }

        return 0;
    }

    /// <summary>#279 (P2.6): o metabolismo do sono. Enquanto dorme, a fome (e a sede) caem neste fator da taxa de vigília (0 = sem mudança: o jeito antigo). Quem dorme 8 h não perde fome como quem corre 8 h.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepHungerFactor { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double SleepThirstFactor { get; init; }

    public const int DefaultMealTimeDeficit = 65;

    [System.Text.Json.Serialization.JsonIgnore]
    public int MealTimeDeficit => MealDeficit > 0 ? MealDeficit : DefaultMealTimeDeficit;

    /// <summary>Saúde dinâmica, desnutrição e amamentação (AD-134). Snapshot ou cenário sem o campo herda o padrão de época;
    /// <see cref="LivingWorld.Domain.Health.PhysiologyRules.Static"/> volta à saúde estática.</summary>
    public LivingWorld.Domain.Health.PhysiologyRules Physiology { get; init; } = LivingWorld.Domain.Health.PhysiologyRules.Default;

    /// <summary>Memória da própria vida, emoção e humor (AD-138). Snapshot ou cenário sem o campo herda o padrão;
    /// <see cref="LivingWorld.Domain.Cognition.PsycheRules.Disabled"/> desliga.</summary>
    public LivingWorld.Domain.Cognition.PsycheRules Psyche { get; init; } = LivingWorld.Domain.Cognition.PsycheRules.Default;

    /// <summary>#148: o que as pessoas podem querer da vida (<c>Aspirations</c>). Nulo ou sem tipos = ninguém aspira a nada (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Cognition.Aspirations.AspirationCatalog? Aspirations { get; init; }

    /// <summary>Como a casa se abastece no mercado (AD-148). Snapshot ou cenário sem o campo herda o padrão;
    /// <see cref="ProvisioningRules.Legacy"/> volta ao jeito antigo.</summary>
    public ProvisioningRules Provisioning { get; init; } = ProvisioningRules.Default;

    /// <summary>#147: as necessidades de dentro que o cenário declara (<c>NeedCatalog</c>). Nulo = só as quatro do corpo (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Domain.Behavior.Needs.NeedCatalog? Catalog { get; init; }

    /// <summary>#147: o peso de cada necessidade do corpo na decisão; nulo = todas 1, como sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BodyNeedWeights? BodyWeights { get; init; }

    /// <summary>O que a vista de alguém à beira da morte faz com quem está perto (#1214). Nulo = <see cref="DyingInSightRules.Default"/> (e fora do
    /// snapshot); <see cref="DyingInSightRules.Legacy"/> volta à fuga de todos.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DyingInSightRules? DyingInSight { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public DyingInSightRules DyingInSightOrDefault => DyingInSight ?? DyingInSightRules.Default;

    /// <summary>O cuidado de si e da casa no dia a dia (<c>SelfCare</c>). Nulo = o mundo de antes dele (fora do snapshot e do hash).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SelfCareRules? SelfCare { get; init; }

    /// <summary>Horas com a fome em zero até a morte. 0 = regra antiga (o tempo que a fome leva de 100 a 0, uns dois dias): o
    /// corpo aguenta semanas sem comer, e o cenário declara quantas (AD-128). A sede continua matando em dias.</summary>
    public long StarvationTicks =>
        StarvationSurvivalHours > 0 ? (long)Math.Ceiling(StarvationSurvivalHours)
        : HungerDecayPerHour > 0 ? (long)Math.Ceiling(100.0 / HungerDecayPerHour) : long.MaxValue;

    /// <summary>45 dias: jejum total leva de seis semanas a dois meses para matar (grevistas de fome: 45 a 61 dias).</summary>
    public const double DefaultStarvationSurvivalHours = 45 * 24;

    public static Result<NeedsRules> Create(
        double hungerDecayPerHour, double thirstDecayPerHour, double sleepDecayPerHour, double socialDecayPerHour,
        int urgencyThreshold, int maxActionSelectionSteps, bool hysteresisEnabled, double continuityBonus,
        double homelessSleepEfficiency, double starvationSurvivalHours = 0)
    {
        if (hungerDecayPerHour < 0) return Result<NeedsRules>.Fail("HungerDecayPerHour: deve ser >= 0");
        if (thirstDecayPerHour < 0) return Result<NeedsRules>.Fail("ThirstDecayPerHour: deve ser >= 0");
        if (sleepDecayPerHour < 0) return Result<NeedsRules>.Fail("SleepDecayPerHour: deve ser >= 0");
        if (socialDecayPerHour < 0) return Result<NeedsRules>.Fail("SocialDecayPerHour: deve ser >= 0");
        if (urgencyThreshold is < 0 or > 100) return Result<NeedsRules>.Fail("UrgencyThreshold: fora de [0,100]");
        if (maxActionSelectionSteps <= 0) return Result<NeedsRules>.Fail("MaxActionSelectionSteps: deve ser positivo");
        if (continuityBonus < 0) return Result<NeedsRules>.Fail("ContinuityBonus: deve ser >= 0");
        if (homelessSleepEfficiency is < 0 or > 1)
            return Result<NeedsRules>.Fail("HomelessSleepEfficiency: fora de [0,1]");

        if (starvationSurvivalHours < 0) return Result<NeedsRules>.Fail("StarvationSurvivalHours: deve ser >= 0");

        return Result<NeedsRules>.Ok(new NeedsRules(
            hungerDecayPerHour, thirstDecayPerHour, sleepDecayPerHour, socialDecayPerHour,
            urgencyThreshold, maxActionSelectionSteps, hysteresisEnabled, continuityBonus, homelessSleepEfficiency,
            starvationSurvivalHours));
    }
}

/// <summary>#147: quanto cada necessidade do corpo pesa na utilidade da ação que a serve (1 = o déficit dela).</summary>
public sealed record BodyNeedWeights(double Hunger = 1, double Thirst = 1, double Sleep = 1, double Social = 1);
