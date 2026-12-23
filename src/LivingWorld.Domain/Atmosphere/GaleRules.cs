namespace LivingWorld.Domain.Atmosphere;

/// <summary>#317 (ADR-0071): o que o vendaval faz com as pessoas e com a lavoura. A partir de <see cref="WindMs"/> (força 8 na escala de Beaufort:
/// andar contra o vento é difícil) todos largam o que fazem ao ar livre e se abrigam. Acima de <see cref="HurtMs"/> (força 9: o vento derruba
/// gente e arranca telha) quem está na rua pode se ferir.</summary>
public sealed record GaleRules
{
    public double WindMs { get; init; } = 17.2;
    public double HurtMs { get; init; } = 20.8;

    /// <summary>Quem está na rua a até tantos minutos de casa corre para casa; mais longe, para a casa ou a oficina com prédio mais perto (escolhido).</summary>
    public double HomeWalkMinutes { get; init; } = 15;

    /// <summary>Chance de se ferir por hora na rua, por m/s acima de <see cref="HurtMs"/>, e a saúde que o ferimento tira (escolhidos).</summary>
    public double HurtPerHourPerMs { get; init; } = 0.003;
    public int HurtHealth { get; init; } = 15;

    /// <summary>Parte do grão em pé que cada dia de vendaval deita e perde (escolhido, dentro dos 7% a 80% de Berry et al. 2004 para o trigo acamado).</summary>
    public double CropLoss { get; init; } = 0.2;

    /// <summary>A chance de se ferir numa hora na rua com vento de <paramref name="windMs"/>.</summary>
    public double HurtChance(double windMs) => Math.Clamp((windMs - HurtMs) * HurtPerHourPerMs, 0, 1);

    public static string? Validate(GaleRules r) =>
        !(r.WindMs is >= 5 and <= 100) ? "WindMs: fora de [5, 100]"
        : !(r.HurtMs >= r.WindMs && r.HurtMs <= 200) ? "HurtMs: precisa ser pelo menos WindMs e até 200"
        : !(r.HomeWalkMinutes is >= 0 and <= 600) ? "HomeWalkMinutes: fora de [0, 600]"
        : !(r.HurtPerHourPerMs is >= 0 and <= 1) ? "HurtPerHourPerMs: fora de [0, 1]"
        : r.HurtHealth is < 0 or > 100 ? "HurtHealth: fora de [0, 100]"
        : !(r.CropLoss is >= 0 and <= 1) ? "CropLoss: fora de [0, 1]" : null;
}
