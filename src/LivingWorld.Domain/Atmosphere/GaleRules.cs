using System.Text.Json.Serialization;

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

    /// <summary>#966: parte do vento do ciclone das latitudes médias que chega à cidade; nulo (o padrão, fora do snapshot) = ele só traz chuva. Só conta
    /// a partir de <see cref="WindMs"/>: o vento comum dele já está na climatologia do lugar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CycloneWindShare { get; init; }

    /// <summary>#966: quantas horas antes o céu e o mar avisam. Com o aviso, quem está na rua se recolhe na hora anterior ao vendaval, e o fim dele
    /// também vira notícia. Nulo (o padrão, fora do snapshot) = ele chega sem aviso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? WarningHours { get; init; }

    /// <summary>O vento (m/s) que o ciclone das latitudes médias traz a <paramref name="km"/> do centro: metade no centro, o maior a 3/10 do raio, 3/10
    /// na borda (forma escolhida; a frequência se confere em <c>docs/domain/planet-storms.md</c>); 0 se não chega a vendaval.</summary>
    public double CycloneWindAt(StormFix fix, double km)
    {
        double x = km / fix.RadiusKm;
        if (CycloneWindShare is not { } share || x >= 1) return 0;
        double wind = share * fix.WindMs * (x < 0.3 ? 0.5 + x / 0.6 : 1.3 - x);
        return wind >= WindMs ? wind : 0;
    }

    /// <summary>A chance de se ferir numa hora na rua com vento de <paramref name="windMs"/>.</summary>
    public double HurtChance(double windMs) => Math.Clamp((windMs - HurtMs) * HurtPerHourPerMs, 0, 1);

    public static string? Validate(GaleRules r) =>
        !(r.WindMs is >= 5 and <= 100) ? "WindMs: fora de [5, 100]"
        : !(r.HurtMs >= r.WindMs && r.HurtMs <= 200) ? "HurtMs: precisa ser pelo menos WindMs e até 200"
        : !(r.HomeWalkMinutes is >= 0 and <= 600) ? "HomeWalkMinutes: fora de [0, 600]"
        : !(r.HurtPerHourPerMs is >= 0 and <= 1) ? "HurtPerHourPerMs: fora de [0, 1]"
        : r.HurtHealth is < 0 or > 100 ? "HurtHealth: fora de [0, 100]"
        : !(r.CropLoss is >= 0 and <= 1) ? "CropLoss: fora de [0, 1]"
        : r.CycloneWindShare is { } share && !(share is >= 0 and <= 2) ? "CycloneWindShare: fora de [0, 2]"
        : r.WarningHours is < 1 or > 12 ? "WarningHours: fora de [1, 12]" : null;
}
