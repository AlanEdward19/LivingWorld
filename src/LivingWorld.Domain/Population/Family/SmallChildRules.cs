namespace LivingWorld.Domain.Population.Family;

/// <summary>Criança pequena e quem cuida dela (#201). Ao sair de casa, quem deixaria a pequena sem ninguém pesa o risco de ela ficar só (as
/// horas fora, a idade, a sede e a fome que vão apertar, o leite que só ele dá) contra o peso dela no colo, e a leva ou a deixa. Levada, ela
/// ocupa a carga e alonga o passo do adulto, vai aonde ele vai e bebe e come do que ele tem. Os números sem fonte citada em
/// <c>docs/domain/small-children.md</c> são escolha. Nulo em <see cref="FamilyRules.SmallChild"/> = a pequena fica sempre em casa.</summary>
public sealed record SmallChildRules
{
    public static SmallChildRules Default { get; } = new();

    /// <summary>Até esta idade (exclusive) a criança não fica só sem que isso pese.</summary>
    public int UntilAgeYears { get; init; } = 5;

    /// <summary>Desta idade em diante ela vai andando de mão dada; antes, no colo ou nas costas.</summary>
    public int WalksFromAgeYears { get; init; } = 3;

    /// <summary>Parte do peso de quem já anda que ainda cansa e atrasa o adulto (colo em trechos, passo curto).</summary>
    public double WalkerLoadShare { get; init; } = 0.3;

    /// <summary>Quem pode ficar com ela: alguém da casa a partir desta idade (o irmão mais velho).</summary>
    public int MinderFromAgeYears { get; init; } = 8;

    /// <summary>Quem pode levá-la.</summary>
    public int CarrierFromAgeYears { get; init; } = 12;

    /// <summary>Quantas um adulto leva de uma vez.</summary>
    public int MaxPerCarrier { get; init; } = 2;

    /// <summary>Risco sentido por hora só, para um recém-nascido (cai em linha reta até <see cref="UntilAgeYears"/>).</summary>
    public double RiskPerHourAlone { get; init; } = 0.15;

    /// <summary>Risco sentido a mais quando a sede ou a fome dela aperta antes da volta (cada uma), ou quando só quem sai tem leite.</summary>
    public double UnmetNeedRisk { get; init; } = 0.4;

    /// <summary>Peso da carga (a parte da carga a pé que ela ocupa) contra o risco.</summary>
    public double BurdenWeight { get; init; } = 0.5;

    /// <summary>Quantas vezes o acidente da idade é mais provável por hora sem ninguém.</summary>
    public double AloneAccidentFactor { get; init; } = 10;

    /// <summary>Sem ninguém que dê de comer e beber, o choro traz um vizinho quando o déficit chega aqui (0–100).</summary>
    public int NeighbourHearsDeficit { get; init; } = 80;

    /// <summary>O leite pede a mulher ao lado da criança. Falso = mama de longe, como antes.</summary>
    public bool MilkNeedsPresence { get; init; } = true;

    /// <summary>Erro que cita o campo, ou nulo se os números servem.</summary>
    public string? Validate()
    {
        if (UntilAgeYears is < 1 or > 12) return "SmallChild.UntilAgeYears: deve estar em [1,12]";
        if (WalksFromAgeYears is < 0 or > 12) return "SmallChild.WalksFromAgeYears: deve estar em [0,12]";
        if (WalkerLoadShare is not (>= 0 and <= 1)) return "SmallChild.WalkerLoadShare: deve estar em [0,1]";
        if (MinderFromAgeYears < UntilAgeYears || MinderFromAgeYears > 30) return "SmallChild.MinderFromAgeYears: deve estar entre UntilAgeYears e 30";
        if (CarrierFromAgeYears < UntilAgeYears || CarrierFromAgeYears > 30) return "SmallChild.CarrierFromAgeYears: deve estar entre UntilAgeYears e 30";
        if (MaxPerCarrier is < 0 or > 6) return "SmallChild.MaxPerCarrier: deve estar em [0,6]";
        if (RiskPerHourAlone is not (>= 0 and <= 10)) return "SmallChild.RiskPerHourAlone: deve estar em [0,10]";
        if (UnmetNeedRisk is not (>= 0 and <= 10)) return "SmallChild.UnmetNeedRisk: deve estar em [0,10]";
        if (BurdenWeight is not (>= 0 and <= 10)) return "SmallChild.BurdenWeight: deve estar em [0,10]";
        if (AloneAccidentFactor is not (>= 1 and <= 1000)) return "SmallChild.AloneAccidentFactor: deve estar em [1,1000]";
        return NeighbourHearsDeficit is < 50 or > 100 ? "SmallChild.NeighbourHearsDeficit: deve estar em [50,100]" : null;
    }
}

/// <summary>As pequenas que a pessoa leva consigo (ids em ordem) e quanto pesam para ela (g).</summary>
public sealed record ArmsLoad(IReadOnlyList<long> Children, int Grams);
