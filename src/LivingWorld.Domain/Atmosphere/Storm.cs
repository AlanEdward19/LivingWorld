using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: tipo da tempestade de grande escala; o nome em camelCase é contrato da rota <c>/planet/{bodyId}/weather</c>.</summary>
public enum StormKind : byte
{
    /// <summary>Ciclone das latitudes médias (frentes, chuva larga).</summary>
    Cyclone = 0,
    TropicalDepression = 1,
    TropicalStorm = 2,
    Hurricane = 3,
}

/// <summary>Um ponto do caminho: horas desde o nascimento do mundo, lugar, vento máximo (m/s), raio (km) e para onde anda (graus
/// a partir do norte, sentido horário).</summary>
public readonly record struct StormFix(double Hour, double LatDeg, double LonDeg, double WindMs, double RadiusKm, double HeadingDeg);

/// <summary>#311: uma tempestade do nascimento ao fim: o caminho inteiro, de <see cref="StepHours"/> em <see cref="StepHours"/> horas.</summary>
public sealed class Storm
{
    public const int StepHours = 6;

    public long Id { get; }
    public bool Tropical { get; }
    public IReadOnlyList<StormFix> Track { get; }
    public double PeakWindMs { get; }

    internal Storm(long id, bool tropical, IReadOnlyList<StormFix> track)
    {
        Id = id; Tropical = tropical; Track = track;
        foreach (var fix in track) PeakWindMs = Math.Max(PeakWindMs, fix.WindMs);
    }

    public double BornHour => Track[0].Hour;
    public double EndHour => Track[^1].Hour;

    /// <summary>Onde está na hora pedida, interpolado entre dois pontos; nulo antes de nascer e depois do fim.</summary>
    public StormFix? At(double hour)
    {
        if (hour < BornHour || hour > EndHour) return null;
        double x = (hour - BornHour) / StepHours;
        int k = Math.Min((int)x, Track.Count - 1);
        if (k == Track.Count - 1) return Track[k];
        double t = x - k;
        StormFix a = Track[k], b = Track[k + 1];
        double dLon = Wrap(b.LonDeg - a.LonDeg);
        return new StormFix(hour, a.LatDeg + (b.LatDeg - a.LatDeg) * t, Wrap(a.LonDeg + dLon * t), a.WindMs + (b.WindMs - a.WindMs) * t,
            a.RadiusKm + (b.RadiusKm - a.RadiusKm) * t, a.HeadingDeg);
    }

    public StormKind KindAt(double windMs, StormRules rules) => !Tropical ? StormKind.Cyclone
        : windMs >= rules.HurricaneWindMs ? StormKind.Hurricane : windMs >= rules.NamedWindMs ? StormKind.TropicalStorm : StormKind.TropicalDepression;

    /// <summary>Longitude em [−180, 180).</summary>
    internal static double Wrap(double lon) => lon - 360 * Math.Floor((lon + 180) / 360);

    /// <summary>Distância (km) sobre a esfera, pela corda (exata para perto; erro &lt; 1% até 3.000 km na Terra).</summary>
    public static double DistanceKm(double lat0, double lon0, double lat1, double lon1, double radiusKm)
    {
        double c0 = DeterministicMath.CosTurns(lat0 / 360), c1 = DeterministicMath.CosTurns(lat1 / 360), dl = (lon1 - lon0) / 360;
        double x = c1 * DeterministicMath.CosTurns(dl) - c0, y = c1 * DeterministicMath.SinTurns(dl);
        double z = DeterministicMath.SinTurns(lat1 / 360) - DeterministicMath.SinTurns(lat0 / 360);
        return radiusKm * Math.Sqrt(x * x + y * y + z * z);
    }
}
