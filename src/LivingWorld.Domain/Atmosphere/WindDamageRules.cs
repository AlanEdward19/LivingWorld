namespace LivingWorld.Domain.Atmosphere;

/// <summary>#317 (ADR-0071): quanto da estrutura de um prédio o vento de um dia destrói. Curva de Emanuel (2011): abaixo de
/// <see cref="ThresholdMs"/> nada; em <see cref="HalfMs"/>, metade; cresce com o cubo do que passa do limiar. Os padrões são os dele para casa de
/// hoje (25,7 e 74,7 m/s); casa mais fraca se escreve com valores menores.</summary>
public sealed record WindDamageRules
{
    public double ThresholdMs { get; init; } = 25.7;
    public double HalfMs { get; init; } = 74.7;

    /// <summary>A parte destruída (0 a 1) com vento de <paramref name="windMs"/>.</summary>
    public double Fraction(double windMs)
    {
        double over = Math.Max(0, windMs - ThresholdMs) / (HalfMs - ThresholdMs), cube = over * over * over;
        return cube / (1 + cube);
    }

    public static string? Validate(WindDamageRules r) =>
        !(r.ThresholdMs is >= 5 and <= 100) ? "ThresholdMs: fora de [5, 100]"
        : !(r.HalfMs > r.ThresholdMs && r.HalfMs <= 300) ? "HalfMs: precisa ser maior que ThresholdMs e até 300" : null;
}
