using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): a órbita como dado e a posição como função pura do tempo do mundo (zero custo por tick). O cliente faz a
/// MESMA conta com os mesmos campos (<c>docs/domain/cosmos.md</c>). Ângulos em graus; plano de referência = a eclíptica do sistema.
/// <para><b>Longitude média</b> L(t) = Node + Peri + M0 + 360·t/PeriodMs: <see cref="PeriodMs"/> é o período sideral. A precessão é
/// opcional (0 = parada): o nodo anda 360° em <see cref="NodePeriodMs"/> e a longitude do periastro (Node + Peri) em
/// <see cref="ApsisPeriodMs"/> (negativo = retrógrado). A anomalia média é M(t) = L(t) − longitude do periastro(t).</para></summary>
public readonly record struct KeplerOrbit(
    double SemiMajorAxisKm, double Eccentricity, double InclinationDeg, double NodeDeg, double PeriDeg, double M0Deg, long PeriodMs,
    long NodePeriodMs = 0, long ApsisPeriodMs = 0)
{
    public double PeriapsisKm => SemiMajorAxisKm * (1 - Eccentricity);

    /// <summary>Volta percorrida em <paramref name="ms"/>: o resto é inteiro, então não perde precisão longe da época.</summary>
    private static double Turns(long ms, long period) => period == 0 ? 0 : (double)(ms % period) / period;

    /// <summary>Longitude média (voltas) no instante.</summary>
    public double MeanLongitudeTurns(long ms) => (NodeDeg + PeriDeg + M0Deg) / 360 + Turns(ms, PeriodMs);

    public double NodeTurns(long ms) => NodeDeg / 360 + Turns(ms, NodePeriodMs);

    /// <summary>Longitude do periastro (voltas) no instante.</summary>
    public double ApsisTurns(long ms) => (NodeDeg + PeriDeg) / 360 + Turns(ms, ApsisPeriodMs);

    /// <summary>Posição relativa ao corpo pai, em km.</summary>
    public Vec3 PositionKm(long ms)
    {
        double node = NodeTurns(ms), peri = ApsisTurns(ms) - node;
        return AtAnomaly(EccentricAnomalyTurns(CosmosMath.Signed(MeanLongitudeTurns(ms) - ApsisTurns(ms)), Eccentricity), node, peri);
    }

    /// <summary>Ponto da órbita na anomalia excêntrica dada (voltas), com o nodo e o argumento do periastro (voltas) do instante.</summary>
    public Vec3 AtAnomaly(double anomaly, double node, double peri)
    {
        double x = SemiMajorAxisKm * (DeterministicMath.CosTurns(anomaly) - Eccentricity);
        double y = SemiMajorAxisKm * Math.Sqrt(1 - Eccentricity * Eccentricity) * DeterministicMath.SinTurns(anomaly);

        double cw = DeterministicMath.CosTurns(peri), sw = DeterministicMath.SinTurns(peri);
        double cn = DeterministicMath.CosTurns(node), sn = DeterministicMath.SinTurns(node);
        double ci = DeterministicMath.CosTurns(InclinationDeg / 360), si = DeterministicMath.SinTurns(InclinationDeg / 360);
        double u = x * cw - y * sw, v = x * sw + y * cw;
        return new Vec3(u * cn - v * ci * sn, u * sn + v * ci * cn, v * si);
    }

    /// <summary>Equação de Kepler M = E − e·sen E, em voltas, por Newton com a bisseção de guarda (converge até e = 0,9999).</summary>
    public static double EccentricAnomalyTurns(double meanTurns, double e)
    {
        if (e <= 0) return meanTurns;
        double m = Math.Abs(meanTurns), k = e / CosmosMath.TwoPi;
        double lo = m, hi = Math.Min(0.5, m + k), x = Math.Min(hi, m + k * DeterministicMath.SinTurns(m));
        for (int i = 0; i < 60; i++)
        {
            double f = x - k * DeterministicMath.SinTurns(x) - m;
            if (f > 0) hi = x; else lo = x;
            double next = x - f / (1 - e * DeterministicMath.CosTurns(x));
            if (!(next >= lo && next <= hi)) next = (lo + hi) / 2;
            if (Math.Abs(next - x) < 1e-15) { x = next; break; }
            x = next;
        }
        return meanTurns < 0 ? -x : x;
    }

    /// <summary>Terceira lei: período (ms) da órbita de semieixo <paramref name="aKm"/> em torno de <paramref name="massKg"/>.</summary>
    public static long PeriodOf(double aKm, double massKg)
    {
        double a = aKm * 1000;
        return Math.Max(1, (long)Math.Round(CosmosMath.TwoPi * Math.Sqrt(a * a * a / (CosmosMath.G * massKg)) * 1000));
    }

    /// <summary>Terceira lei ao contrário: semieixo (km) da órbita de período <paramref name="periodMs"/>.</summary>
    public static double SemiMajorAxisOf(long periodMs, double massKg)
    {
        double t = periodMs / 1000.0 / CosmosMath.TwoPi;
        return CosmosMath.Pow(CosmosMath.G * massKg * t * t, 1.0 / 3) / 1000;
    }
}
