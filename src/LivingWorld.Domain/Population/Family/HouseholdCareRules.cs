namespace LivingWorld.Domain.Population.Family;

/// <summary>Gravidez e velhice no dia a dia da casa (#151), dado de cenário: quanto trabalho a gestante e a parida deixam, quando o
/// corpo do velho não dá mais para o trabalho pesado, quando ele depende de alguém e quanto do trabalho de quem cuida isso custa.
/// Fica em <see cref="FamilyRules.Care"/>; nulo = desligado (fora do snapshot e do hash). Fontes em
/// <c>docs/domain/household-care.md</c>; o que não tem medida achada está marcado lá como calibração.</summary>
public sealed record HouseholdCareRules
{
    /// <summary>Dias desde a concepção em que começa o último terço da gestação.</summary>
    public int LatePregnancyFromDays { get; init; } = 180;

    /// <summary>Parte dos dias de trabalho que a gestante deixa no último terço, com alguém da casa cobrindo a parte dela.</summary>
    public double LatePregnancyRestShare { get; init; } = 0.35;

    /// <summary>Primeiros dias depois do parto sem trabalho nenhum.</summary>
    public int LyingInDays { get; init; } = 14;

    /// <summary>Dias do resguardo inteiro (o costume dos 40 dias até a purificação).</summary>
    public int ConfinementDays { get; init; } = 40;

    /// <summary>Parte dos dias de trabalho que ela ainda deixa entre <see cref="LyingInDays"/> e <see cref="ConfinementDays"/>.</summary>
    public double ConfinementRestShare { get; init; } = 0.6;

    /// <summary>Do descanso que a gestante ou a parida teria, quanto sobra quando a casa não tem outro adulto para cobrir.</summary>
    public double RestShareWithoutHelp { get; init; } = 0.6;

    /// <summary>Parte dos dias de trabalho que quem cobre a gestante ou a parida perde.</summary>
    public double HelperWorkShare { get; init; } = 0.10;

    /// <summary>Idade abaixo da qual a queda da capacidade não é velhice (é doença ou fome, com o cuidado do doente): só corta conta.</summary>
    public double OldAgeFromYears { get; init; } = 50;

    /// <summary>Capacidade do corpo (músculo sobre o da mesma pessoa adulta × saúde, 0..1) abaixo da qual se larga o trabalho pesado.</summary>
    public double HeavyWorkMinCapacity { get; init; } = 0.60;

    /// <summary>Capacidade abaixo da qual a pessoa depende de alguém da casa.</summary>
    public double DependentBelowCapacity { get; init; } = 0.45;

    /// <summary>Quanto a capacidade tem de passar do limiar para a pessoa sair do estado (o corpo que oscila não entra e sai todo mês).</summary>
    public double RecoveryMargin { get; init; } = 0.05;

    /// <summary>Ofícios leves, que a capacidade baixa não encerra.</summary>
    public IReadOnlyList<int> LightProfessionIds { get; init; } = [];

    /// <summary>Parte dos dias de trabalho que quem cuida de um idoso dependente perde.</summary>
    public double CaregiverWorkShare { get; init; } = 0.20;

    /// <summary>Idade mínima de quem cuida.</summary>
    public int CaregiverMinAgeYears { get; init; } = 14;

    /// <summary>Multiplicador do risco de morte do idoso dependente sem ninguém que cuide dele.</summary>
    public double UncaredHazard { get; init; } = 1.6;

    /// <summary>Quanto o avô que ficou em casa acelera o que a criança da casa aprende (tarefa leve: criar e ensinar). 1 = nada.</summary>
    public double RetiredTeachingGain { get; init; } = 1.3;

    /// <summary>O idoso dependente sem cuidador em casa é procurado pelos parentes. Falso = fica só.</summary>
    public bool KinTakeIn { get; init; } = true;

    /// <summary>Dias entre uma procura de parente e a seguinte.</summary>
    public int TakeInRetryDays { get; init; } = 30;

    /// <summary>Peso do laço de quem é chamado a acolher o idoso: filho, neto, irmão, sobrinho; <see cref="AffectionBond"/> vale para quem
    /// gosta dele e multiplica o afeto. Calibração sem fonte medida.</summary>
    public double ChildBond { get; init; } = 1.0;
    public double GrandchildBond { get; init; } = 0.7;
    public double SiblingBond { get; init; } = 0.6;
    public double NephewBond { get; init; } = 0.4;
    public double AffectionBond { get; init; } = 0.5;

    /// <summary>Afeto (0–100) a partir do qual quem não é parente entra na conta.</summary>
    public int MinimumAffection { get; init; } = 50;

    /// <summary>Meses de salário mínimo por boca com que os meios da casa que acolhe contam a metade (o mesmo do acolhimento do órfão).</summary>
    public double HostMeansHalfMonths { get; init; } = 6;

    /// <summary>Quanto pesa a casa sem moeda nenhuma (a com moeda de sobra pesa 1).</summary>
    public double HostPoorWeight { get; init; } = 0.3;

    /// <summary>Quanto cada morador da casa que acolhe a torna menos procurada: peso ÷ (1 + isto × moradores).</summary>
    public double HostCrowding { get; init; } = 0.15;

    /// <summary>Chance de o parente chamado aceitar com altruísmo 0; sobe em linha até 1 com altruísmo 100.</summary>
    public double HostWillingFloor { get; init; } = 0.3;

    public static HouseholdCareRules PreIndustrial { get; } = new();

    public string? Validate()
    {
        foreach (var (name, value) in new[]
                 {
                     (nameof(LatePregnancyRestShare), LatePregnancyRestShare), (nameof(ConfinementRestShare), ConfinementRestShare),
                     (nameof(RestShareWithoutHelp), RestShareWithoutHelp), (nameof(HelperWorkShare), HelperWorkShare),
                     (nameof(HeavyWorkMinCapacity), HeavyWorkMinCapacity), (nameof(DependentBelowCapacity), DependentBelowCapacity),
                     (nameof(RecoveryMargin), RecoveryMargin), (nameof(CaregiverWorkShare), CaregiverWorkShare),
                     (nameof(ChildBond), ChildBond), (nameof(GrandchildBond), GrandchildBond), (nameof(SiblingBond), SiblingBond),
                     (nameof(NephewBond), NephewBond), (nameof(AffectionBond), AffectionBond),
                     (nameof(HostPoorWeight), HostPoorWeight), (nameof(HostCrowding), HostCrowding), (nameof(HostWillingFloor), HostWillingFloor),
                 })
            if (!(value is >= 0 and <= 1)) return $"HouseholdCare.{name}: fora de [0,1]";
        if (DependentBelowCapacity > HeavyWorkMinCapacity) return "HouseholdCare.DependentBelowCapacity: deve ser <= HeavyWorkMinCapacity";
        if (LatePregnancyFromDays < 0 || LyingInDays < 0 || ConfinementDays < LyingInDays)
            return "HouseholdCare: dias negativos ou ConfinementDays < LyingInDays";
        if (!(OldAgeFromYears >= 0) || CaregiverMinAgeYears < 0 || TakeInRetryDays <= 0) return "HouseholdCare: idade negativa ou TakeInRetryDays <= 0";
        if (MinimumAffection is < 0 or > 100 || !(HostMeansHalfMonths > 0)) return "HouseholdCare: MinimumAffection fora de [0,100] ou HostMeansHalfMonths <= 0";
        if (!(UncaredHazard >= 1) || !(RetiredTeachingGain >= 1)) return "HouseholdCare.UncaredHazard/RetiredTeachingGain: devem ser >= 1";
        return null;
    }
}
