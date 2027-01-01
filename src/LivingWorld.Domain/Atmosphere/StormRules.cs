using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311 (ADR-0071): as tempestades de grande escala como dado. Nascem, andam e morrem por causa física: o furacão, de mar
/// quente longe do equador (sem o giro do planeta não há furacão) e com pouco cisalhamento, e perde força em terra e em mar frio; o
/// ciclone das latitudes médias, do contraste de temperatura. Padrões = Terra (Gray 1968; Emanuel 1988; DeMaria e Kaplan 1994;
/// Kaplan e DeMaria 1995; ver <c>docs/domain/planet-storms.md</c>).</summary>
public sealed record StormRules
{
    /// <summary>Mar mais frio que isto não gera nem sustenta furacão (°C; Gray: 26,5), num planeta com o mar tropical de
    /// <see cref="ReferenceTropicalSeaC"/> (média do ano entre 20° N e 20° S; Terra 27). Noutro, o limiar e o vento potencial andam com a
    /// média (Vecchi e Soden 2007: o que conta é o mar estar mais quente que o resto dos trópicos), até o piso absoluto
    /// <see cref="TropicalFloorSeaC"/>.</summary>
    public double TropicalMinSeaC { get; init; } = 26.5;
    public double ReferenceTropicalSeaC { get; init; } = 27;
    public double TropicalFloorSeaC { get; init; } = 20;

    /// <summary>Latitude mínima do nascimento (graus; ~5).</summary>
    public double TropicalMinLatitudeDeg { get; init; } = 5;

    /// <summary>Sementes de ciclone tropical por dia em cada 10 milhões de km² de mar em condição plena (escolhido para ~85 tempestades
    /// nomeadas por ano na Terra).</summary>
    public double TropicalSeedsPerDay { get; init; } = 0.095;

    /// <summary>Cisalhamento (contraste norte–sul, °C por 1.000 km) que impede o nascimento.</summary>
    public double TropicalMaxShear { get; init; } = 7;

    /// <summary>Vento de nascimento (m/s; depressão 12–15) e o limiar da tempestade nomeada e do furacão (17,5 e 33; NHC).</summary>
    public double TropicalSeedWindMs { get; init; } = 14;
    public double NamedWindMs { get; init; } = 17.5;
    public double HurricaneWindMs { get; init; } = 33;

    /// <summary>Vento potencial (m/s) sobre mar de T °C: A + B·e^(C·(T − 30)) (DeMaria e Kaplan 1994): 28 °C → ~67 m/s, 30 °C → 84.</summary>
    public double PotentialBaseMs { get; init; } = 28.2;
    public double PotentialSpanMs { get; init; } = 55.8;
    public double PotentialPerC { get; init; } = 0.1813;

    /// <summary>Quanto da distância até o vento potencial a tempestade ganha por dia sobre mar quente, e quanto o vento decai por hora
    /// em terra (Kaplan e DeMaria: 0,095/h até um resto de 13,7 m/s) e sobre mar frio (por dia).</summary>
    public double IntensificationPerDay { get; init; } = 0.6;
    public double LandDecayPerHour { get; init; } = 0.095;
    public double LandResidualWindMs { get; init; } = 13.7;
    public double ColdSeaDecayPerDay { get; init; } = 0.5;

    /// <summary>Deriva para o polo pelo efeito beta (m/s) e fração do vento que carrega a tempestade.</summary>
    public double BetaDriftMs { get; init; } = 2.0;
    public double SteeringShare { get; init; } = 1.0;

    /// <summary>Ciclones das latitudes médias que nascem por dia em cada 10 milhões de km² de contraste de temperatura pleno (escolhido
    /// para os ~5 por dia da Terra, somando os hemisférios; Ulbrich et al. 2009), velocidade (m/s) e vida (dias).</summary>
    public double CycloneSeedsPerDay { get; init; } = 0.36;
    public double CycloneSpeedMs { get; init; } = 11;
    public double CycloneLifeDays { get; init; } = 4.5;
    public double CycloneMaxWindMs { get; init; } = 28;

    /// <summary>Raio do ciclone maduro (km; ~1.000) e do vento forte do furacão (km; ~300).</summary>
    public double CycloneRadiusKm { get; init; } = 900;
    public double TropicalRadiusKm { get; init; } = 300;

    /// <summary>Chuva do dia no centro de um furacão, por m/s de vento (mm; 33 m/s → ~130 mm; Lonfat et al. 2004).</summary>
    public double TropicalRainMmPerMs { get; init; } = 4;

    /// <summary>#875: o anel do olho (km), a queda do vento para fora dele (r^−expoente; Holland 1980) e a distância em que a chuva cai a 1/e (km). Nulos = os padrões ao lado,
    /// e fora do snapshot: o mundo salvo antes dos campos abre igual.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? TropicalEyeRingKm { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? TropicalWindFalloff { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? TropicalRainFalloffKm { get; init; }
    [JsonIgnore] public double EyeRingKm => TropicalEyeRingKm ?? 50;
    [JsonIgnore] public double WindFalloff => TropicalWindFalloff ?? 0.6;
    [JsonIgnore] public double RainFalloffKm => TropicalRainFalloffKm ?? 150;

    /// <summary>#317: o que o vento forte faz aos prédios; nulo (o padrão) = nada, e fora do snapshot: o mundo salvo antes da regra abre igual. O
    /// mundo do menu a liga por dado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WindDamageRules? WindDamage { get; init; }

    /// <summary>#317: o que o vendaval faz com as pessoas e a lavoura; nulo (o padrão) = nada, e fora do snapshot, como <see cref="WindDamage"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GaleRules? Gale { get; init; }

    public static string? Validate(StormRules r)
    {
        foreach (var (name, v, lo, hi) in new[]
        {
            ("TropicalMinSeaC", r.TropicalMinSeaC, 0.0, 60.0), ("ReferenceTropicalSeaC", r.ReferenceTropicalSeaC, 0, 60),
            ("TropicalFloorSeaC", r.TropicalFloorSeaC, 0, 60), ("TropicalMinLatitudeDeg", r.TropicalMinLatitudeDeg, 0, 45),
            ("TropicalSeedsPerDay", r.TropicalSeedsPerDay, 0, 2), ("TropicalMaxShear", r.TropicalMaxShear, 0.1, 100),
            ("TropicalSeedWindMs", r.TropicalSeedWindMs, 5, 40), ("NamedWindMs", r.NamedWindMs, 5, 60),
            ("HurricaneWindMs", r.HurricaneWindMs, 10, 100), ("IntensificationPerDay", r.IntensificationPerDay, 0, 2),
            ("LandDecayPerHour", r.LandDecayPerHour, 0, 1), ("LandResidualWindMs", r.LandResidualWindMs, 0, 40),
            ("ColdSeaDecayPerDay", r.ColdSeaDecayPerDay, 0, 5), ("BetaDriftMs", r.BetaDriftMs, 0, 20), ("SteeringShare", r.SteeringShare, 0, 3),
            ("CycloneSeedsPerDay", r.CycloneSeedsPerDay, 0, 5), ("PotentialBaseMs", r.PotentialBaseMs, 0, 100),
            ("PotentialSpanMs", r.PotentialSpanMs, 0, 300), ("PotentialPerC", r.PotentialPerC, 0, 1),
            ("CycloneSpeedMs", r.CycloneSpeedMs, 0, 60), ("CycloneLifeDays", r.CycloneLifeDays, 0.5, 15),
            ("CycloneMaxWindMs", r.CycloneMaxWindMs, 5, 80), ("CycloneRadiusKm", r.CycloneRadiusKm, 50, 5000),
            ("TropicalRadiusKm", r.TropicalRadiusKm, 20, 2000), ("TropicalRainMmPerMs", r.TropicalRainMmPerMs, 0, 50),
            ("TropicalEyeRingKm", r.EyeRingKm, 5, 500), ("TropicalWindFalloff", r.WindFalloff, 0, 3), ("TropicalRainFalloffKm", r.RainFalloffKm, 10, 2000),
        })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        if (r.WindDamage is { } wind && WindDamageRules.Validate(wind) is { } error) return $"WindDamage.{error}";
        if (r.Gale is { } gale && GaleRules.Validate(gale) is { } bad) return $"Gale.{bad}";
        return r.HurricaneWindMs < r.NamedWindMs ? "HurricaneWindMs: menor que NamedWindMs" : null;
    }
}
