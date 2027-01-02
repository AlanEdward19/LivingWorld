namespace LivingWorld.Domain.Population;

/// <summary>#1426: até que ponto quem está ganhando uma briga continua. A conta dá uma saúde: com o alvo nela ou abaixo, a pessoa só prende, ou para. Sai de quem ela é e do que
/// sente por ele; zero ou menos = vai até o fim. Os pesos são pontos de saúde.</summary>
public sealed record MercyRules
{
    /// <summary>A saúde em que alguém de bondade média para, sem raiva nem laço, e o máximo que a conta dá.</summary>
    public double At { get; init; } = 40;
    public double Most { get; init; } = 70;

    /// <summary>O quanto pesa a bondade (amabilidade e altruísmo, de 0 a 1, contra a média).</summary>
    public double PerKindness { get; init; } = 100;

    /// <summary>O quanto pesam gostar do alvo, ou ser parente, e o alvo ser criança.</summary>
    public double PerCare { get; init; } = 80;
    public double PerChild { get; init; } = 40;

    /// <summary>O quanto tiram a raiva do momento e a mágoa dele.</summary>
    public double PerAnger { get; init; } = 20;
    public double PerGrudge { get; init; } = 20;

    /// <summary>O medo de matar à vista de alguém, para quem é medroso e tem o que perder; diante da guarda, o dobro. De máscara, sobra esta parte dele.</summary>
    public double PerWitness { get; init; } = 30;
    public double Masked { get; init; } = 0.3;

    /// <summary>Quantos socos comuns vale, no máximo, um golpe de quem é muito mais forte que gente e não está frio nem enfurecido: o resto da briga ele decide no golpe seguinte.</summary>
    public double BlowPunches { get; init; } = 2;

    /// <summary>Quem prometeu não matar para aqui, seja qual for a conta.</summary>
    public double Vowed { get; init; } = 50;
}
