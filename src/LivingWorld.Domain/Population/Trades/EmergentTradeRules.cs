namespace LivingWorld.Domain.Population.Trades;

/// <summary>Como um ofício nasce da prática (#96, bloco opcional <c>EmergentTrades</c> do cenário; ausente = nenhum nasce). Um ofício é
/// uma prática que várias pessoas da mesma cidade repetem por anos e que paga: ou quem trabalha num lugar junta a ele outra habilidade
/// que domina (o ferreiro que conhece a terra), ou quem não tem emprego vive de um trabalho sem ofício (a obra, a água).</summary>
public sealed record EmergentTradeRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Meses de prática (não precisam ser seguidos: um mês parado desconta um) para a pessoa contar.</summary>
    public int MinMonths { get; init; } = 60;

    /// <summary>Quantas pessoas da mesma cidade, com essa prática, fazem dela um ofício.</summary>
    public int MinPractitioners { get; init; } = 4;

    /// <summary>Quanto se precisa saber da segunda habilidade, em % do teto.</summary>
    public int MinSkillPercent { get; init; } = 25;

    /// <summary>Horas no mês num trabalho sem ofício (obra, pesca) para o mês contar.</summary>
    public int MinActivityHours { get; init; } = 40;

    /// <summary>Chance, em milésimos por mês, de a cidade passar a tratar por ofício a prática que já preenche o resto.</summary>
    public int RecognitionChancePm { get; init; } = 40;

    /// <summary>Quanto da segunda habilidade soma à do ofício em quem junta as duas, em milésimos.</summary>
    public int SynergyPm { get; init; } = 350;

    /// <summary>Quanto o trabalho sem lugar próprio rende a mais com a habilidade no teto, em milésimos.</summary>
    public int ActivityOutputPm { get; init; } = 500;

    /// <summary>Quão depressa se aprende a habilidade nova, relativo às outras, em milésimos.</summary>
    public int LearnRatePm { get; init; } = 900;

    /// <summary>Meses sem ninguém vivo que exerça o ofício até ele ser esquecido (volta se a prática voltar).</summary>
    public int ForgetAfterMonths { get; init; } = 60;

    /// <summary>Máximo de ofícios nascidos vivos ao mesmo tempo (os esquecidos não contam).</summary>
    public int MaxTrades { get; init; } = 12;

    /// <summary>O primeiro campo fora do limite (nulo = válido).</summary>
    public string? Validate()
    {
        (string Name, int Value, int Min, int Max)[] fields =
        [
            (nameof(MinMonths), MinMonths, 1, 600), (nameof(MinPractitioners), MinPractitioners, 1, 1000),
            (nameof(MinSkillPercent), MinSkillPercent, 1, 100), (nameof(MinActivityHours), MinActivityHours, 1, 720),
            (nameof(RecognitionChancePm), RecognitionChancePm, 1, 1000), (nameof(SynergyPm), SynergyPm, 0, 1000),
            (nameof(ActivityOutputPm), ActivityOutputPm, 0, 2000), (nameof(LearnRatePm), LearnRatePm, 100, 3000),
            (nameof(ForgetAfterMonths), ForgetAfterMonths, 1, 12000), (nameof(MaxTrades), MaxTrades, 1, 100),
        ];
        foreach (var (name, value, min, max) in fields)
            if (value < min || value > max) return $"{name}: de {min} a {max}";
        return null;
    }
}
