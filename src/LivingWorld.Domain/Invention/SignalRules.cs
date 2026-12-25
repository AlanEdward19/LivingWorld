namespace LivingWorld.Domain.Invention;

/// <summary>#187: a informação como grandeza do motor. Um pedido de socorro tem origem, destino, meio e tempo de viagem; a pé vai no passo
/// de quem leva, e um oco percutido leva longe o que a física do som deixar. Nenhum meio é escrito: quem espera demais pela resposta
/// inventa. Ausente no mundo = todos sabem de tudo na hora, como antes.</summary>
public sealed record SignalRules
{
    public static SignalRules Default { get; } = new();

    /// <summary>Até que distância (m) a necessidade de uma casa se sabe por contato do dia a dia, sem recado. A conferir.</summary>
    public int ContactM { get; init; } = 1000;

    /// <summary>Até que distância (m) quem mora perto nota que uma casa parou (ninguém dela pode sair: de cama, só crianças) e vai ver. Uma hora
    /// a pé. Zero = ninguém nota. A conferir.</summary>
    public int NoticeRangeM { get; init; } = 5000;

    /// <summary>Por quantos dias um pedido recebido vale para quem ouviu.</summary>
    public int NewsDays { get; init; } = 7;

    /// <summary>Alcance da voz gritada (m): o que não passa disso não resolve nada. A conferir (ordem de 200 m em campo aberto).</summary>
    public int VoiceRangeM { get; init; } = 200;

    /// <summary>Potência de quem bate com as duas mãos, sustentada (mW). A conferir.</summary>
    public int StrikePowerMw { get; init; } = 30_000;

    /// <summary>Parte da batida que vira som, em partes por milhão, para uma parede de 1 kg/m²: cai com a massa da parede (lei da massa).</summary>
    public int RadiationPpm { get; init; } = 36_000;

    /// <summary>Teto dessa parte (ppm).</summary>
    public int MaxRadiationPpm { get; init; } = 20_000;

    /// <summary>Intensidade que ainda se distingue do ruído da vila (pW/m²): 3200 = 35 dB.</summary>
    public int AudiblePwM2 { get; init; } = 3200;

    /// <summary>Velocidade do som (m/s).</summary>
    public int SoundMps { get; init; } = 343;

    /// <summary>Distância em que o ar come 10 dB de um som de 1 kHz (m); cresce com o quadrado do comprimento de onda.</summary>
    public int AirAbsorptionM { get; init; } = 2000;

    /// <summary>Peso equivalente da batida no meio da peça (kg): o que a parede precisa aguentar.</summary>
    public int StrikeLoadKg { get; init; } = 20;

    /// <summary>Sinais distintos por minuto que se batem e se entendem. A conferir.</summary>
    public int SignsPerMinute { get; init; } = 20;

    /// <summary>Quantas casas podem repetir o mesmo toque até o destino.</summary>
    public int MaxRelays { get; init; } = 8;

    /// <summary>Primeira regra violada, com o campo; nulo se está tudo certo.</summary>
    public string? Validate() =>
        ContactM < 0 ? "ContactM: não pode ser negativo"
        : NoticeRangeM < 0 ? "NoticeRangeM: não pode ser negativo"
        : NewsDays is < 1 or > 365 ? "NewsDays: entre 1 e 365"
        : VoiceRangeM < 1 ? "VoiceRangeM: maior que zero"
        : StrikePowerMw is < 1 or > 1_000_000 ? "StrikePowerMw: entre 1 e 1000000"
        : RadiationPpm is < 1 or > 1_000_000 ? "RadiationPpm: entre 1 e 1000000"
        : MaxRadiationPpm is < 1 or > 1_000_000 ? "MaxRadiationPpm: entre 1 e 1000000"
        : AudiblePwM2 < 1 ? "AudiblePwM2: maior que zero"
        : SoundMps is < 1 or > 10_000 ? "SoundMps: entre 1 e 10000"
        : AirAbsorptionM < 1 ? "AirAbsorptionM: maior que zero"
        : StrikeLoadKg is < 0 or > 1000 ? "StrikeLoadKg: entre 0 e 1000"
        : SignsPerMinute < 1 ? "SignsPerMinute: maior que zero"
        : MaxRelays is < 0 or > 64 ? "MaxRelays: entre 0 e 64"
        : null;
}

/// <summary>O que o avaliador mediu de um oco percutido (#187, volátil): até onde se ouve (m), a frequência (Hz), a massa e o trabalho.</summary>
public readonly record struct Sounding(FailureMode Failure, long RangeM, int Hertz, long MassG, int BuildMinutes)
{
    public bool Works => Failure == FailureMode.None;
}

public static partial class PhysicsEvaluator
{
    /// <summary>Sonda do som (#187), só inteiros. A maior cavidade ressoa em f = c / 2L; a parede irradia tanto menos quanto mais massa tem
    /// por área; o alcance é onde a intensidade P / 4πr² chega ao ruído, limitado pelo que o ar absorve (∝ 1/f²). Parede fina demais
    /// quebra na batida. Qualquer oco serve; a física escolhe.</summary>
    public static Sounding Sound(IReadOnlyList<DesignPart> parts, InventionRules rules, SignalRules signals, IReadOnlyList<MaterialSpec>? materials = null)
    {
        materials ??= rules.Materials;
        if (!IsBuildable(parts, materials)) return new Sounding(FailureMode.Invalid, 0, 0, 0, 0);
        long mass = 0, best = 0;
        int minutes = 0, hertz = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var m = Find(materials, p.Material)!;
            var coat = p.Coating > 0 ? Find(materials, p.Coating) : null;
            long outer = OuterVolume(p), cavity = p.IsHollow ? CavityVolume(p) : 0;
            long bodyG = (outer - cavity) * m.DensityKgM3 / Million, coatG = coat is null ? 0 : Surface(p) * rules.CoatingMm * coat.DensityKgM3 / Million;
            mass += bodyG + coatG;
            minutes += (int)Math.Min(int.MaxValue / 4, bodyG * (m.GatherMinutesPerKg + m.WorkMinutesPerKg) / 1000 + cavity * m.DensityKgM3 / Million * m.WorkMinutesPerKg / 1000
                + (coat is null ? 0 : coatG * (coat.GatherMinutesPerKg + coat.WorkMinutesPerKg) / 1000) + (i == 0 ? 0 : rules.JointMinutes[(int)p.Joint]));
            if (cavity <= 0) continue;
            int inner = Math.Max(p.LengthMm, Math.Max(p.SpanY, p.SpanZ)) - 2 * p.WallMm;
            if (inner <= 0) continue;
            int f = Math.Max(1, signals.SoundMps * 500 / inner);
            long wallG = Math.Max(1, (long)m.DensityKgM3 * p.WallMm); // g/m²
            long ppm = Math.Min(signals.MaxRadiationPpm, signals.RadiationPpm * 1000L / wallG);
            // r² = P·ppm / (4π·I): mW·ppm = 1e-9 W, I em pW = 1e-12 W → fator 1000; 4π ≈ 12566/1000
            long range = ISqrt(signals.StrikePowerMw * ppm * 1000L / signals.AudiblePwM2 * 1000L / 12566L);
            range = Math.Min(range, (long)signals.AirAbsorptionM * 1_000_000L / ((long)f * f));
            if (range > best) { best = range; hertz = f; }
        }
        if (best <= 0) return new Sounding(FailureMode.Faint, 0, 0, mass, minutes);
        if (!Strong(parts, materials, rules, signals.StrikeLoadKg * 1000L)) return new Sounding(FailureMode.Breaks, best, hertz, mass, minutes);
        return new Sounding(best <= signals.VoiceRangeM ? FailureMode.Faint : FailureMode.None, best, hertz, mass, minutes);
    }
}
