namespace LivingWorld.Domain.Economy;

/// <summary>#172: quem perdeu o emprego vende o dia, procura vaga noutra cidade e sente o tempo parado. Os números são estimativas de
/// jogo com fonte a conferir (a jornada paga por dia, com contrato curto, é a forma comum do trabalho rural pré-industrial).
/// Nulo em <see cref="EconomyRules.DayLabour"/>: só a obra contrata diarista (AD-179), como antes.</summary>
public sealed record DayLabourRules
{
    public static DayLabourRules Default { get; } = new();

    /// <summary>Jornal pago, como fração do jornal do dia do cenário (a mediana dos salários pelos dias do mês).</summary>
    public double PayShare { get; init; } = 1.0;

    /// <summary>Dias de um trato: ao fim dele quem paga decide de novo.</summary>
    public int ContractDays { get; init; } = 7;

    /// <summary>Em quantos dias a fazenda quer ceifar o que está em pé: com menos braço do que isso, toma gente por dia.</summary>
    public int ReapWithinDays { get; init; } = 20;

    /// <summary>Quantas reservas a casa precisa ter para pagar serviço (a reserva é a da obra: dias de jornal por morador).</summary>
    public double HouseComfort { get; init; } = 1.0;

    /// <summary>Quanto da folga exigida a casa perdoa a quem conhece bem (parente ou amigo): 0 = nada, 1 = tudo.</summary>
    public double AcquaintedEase { get; init; } = 0.5;

    /// <summary>Peso da indicação (0 a 1 pelo vínculo mais forte) contra o nome (−1 a 1) na ordem de quem é chamado.</summary>
    public double ReferralWeight { get; init; } = 0.5;

    /// <summary>Nome abaixo do qual um estranho não é chamado (só parente ou amigo chama).</summary>
    public double WorstRegard { get; init; } = -0.4;

    /// <summary>Dias parado antes de procurar vaga em outra cidade.</summary>
    public int SearchAfterDays { get; init; } = 60;

    /// <summary>Quantos meses de salário novo pagam a mudança: a viagem de cada morador, em dias de jornal, tem de caber neles.</summary>
    public double MovePaybackMonths { get; init; } = 6;

    /// <summary>De quantos em quantos dias parado o desemprego pesa de novo no ânimo.</summary>
    public int IdleShameDays { get; init; } = 90;

    /// <summary>Força dessa lembrança, como fração da de ser demitido.</summary>
    public double IdleShame { get; init; } = 0.4;

    /// <summary>O primeiro número fora do domínio, ou nulo.</summary>
    public string? Invalid() =>
        !(PayShare > 0) ? nameof(PayShare)
        : ContractDays < 1 ? nameof(ContractDays)
        : ReapWithinDays < 1 ? nameof(ReapWithinDays)
        : !(HouseComfort >= 0) ? nameof(HouseComfort)
        : !(AcquaintedEase is >= 0 and <= 1) ? nameof(AcquaintedEase)
        : !(ReferralWeight >= 0) ? nameof(ReferralWeight)
        : !(WorstRegard is >= -1 and <= 1) ? nameof(WorstRegard)
        : SearchAfterDays < 1 ? nameof(SearchAfterDays)
        : !(MovePaybackMonths > 0) ? nameof(MovePaybackMonths)
        : IdleShameDays < 1 ? nameof(IdleShameDays)
        : !(IdleShame >= 0) ? nameof(IdleShame) : null;
}
