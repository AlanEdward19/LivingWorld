namespace LivingWorld.Domain.Cultures;

/// <summary>Ideologia (#61, fase 24): a mutação dos valores de uma pessoa, nascida de um acontecimento que marcou a cidade e passada adiante por quem
/// gosta de quem. Campo opcional <c>Ideologies</c> dentro de <c>CultureValues</c>; ausente = nenhuma nasce. Taxas são frações por ano. As
/// magnitudes são suposição declarada, não medida histórica.</summary>
public sealed record IdeologyRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Quanto (pontos somados nos eixos, por 100 moradores) o maior acontecimento do ano precisa ter empurrado a cidade para poder fundar uma.</summary>
    public double MinShock { get; init; } = 1;

    /// <summary>Chance de alguém fundar uma ideologia no ano de um acontecimento desses.</summary>
    public double FoundingPerYear { get; init; } = 0.15;

    /// <summary>Quantos eixos do fundador mudam, e quanto (pontos).</summary>
    public int MutatedAxes { get; init; } = 2;
    public double MutationPoints { get; init; } = 30;

    /// <summary>Limiar de novidade: a menos disto (pontos, média nos eixos das duas) de uma ideologia viva, o fundador adere a ela em vez de fundar outra.</summary>
    public double MinDistance { get; init; } = 15;

    /// <summary>Chance de aderir de quem só gosta de adeptos e já pensa como eles; cai com a parte dos seus que não é adepta e com a distância ao que ela prega.</summary>
    public double ConversionPerYear { get; init; } = 0.3;

    /// <summary>Chance de deixar a ideologia de quem não tem mais nenhum adepto entre os seus.</summary>
    public double LapsePerYear { get; init; } = 0.2;

    /// <summary>Fração da distância ao que a ideologia prega que o adepto percorre por ano, só nos eixos dela.</summary>
    public double ConvictionPerYear { get; init; } = 0.3;

    /// <summary>Quantas vezes mais o que a ideologia prega pesa na decisão do adepto do que o mesmo valor em quem só foi criado assim. Medido em mundos
    /// inteiros (#61): com 1 a ajuda entre casas muda e o uso do tempo não (10 de 20 sementes); com 4, em 15 de 20; com 10, em 19 de 20.</summary>
    public double Zeal { get; init; } = 10;

    /// <summary>O primeiro campo fora do limite (nulo = válido). Uma ideologia não pode mudar mais eixos do que o mundo tem.</summary>
    public string? Validate(int axes)
    {
        foreach (var (name, rate) in new[]
        {
            (nameof(FoundingPerYear), FoundingPerYear), (nameof(ConversionPerYear), ConversionPerYear),
            (nameof(LapsePerYear), LapsePerYear), (nameof(ConvictionPerYear), ConvictionPerYear),
        })
            if (!(rate is >= 0 and <= 1)) return $"{name}: fora de [0,1]";
        foreach (var (name, points) in new[] { (nameof(MutationPoints), MutationPoints), (nameof(MinDistance), MinDistance) })
            if (!(points is >= 0 and <= 100)) return $"{name}: fora de [0,100]";
        if (!(Zeal is >= 0 and <= 100)) return $"{nameof(Zeal)}: fora de [0,100]";
        if (!(MinShock >= 0)) return $"{nameof(MinShock)}: deve ser >= 0";
        return MutatedAxes < 1 || MutatedAxes > axes ? $"{nameof(MutatedAxes)}: de 1 a {axes}" : null;
    }
}
