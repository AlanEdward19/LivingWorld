using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: pressão e vento da superfície num mês. Cinturões das células de Hadley, Ferrel e polar em volta da zona de
/// convergência (que segue o lugar mais quente e por isso entra no continente no verão: a monção), mais a baixa térmica sobre a
/// terra quente e a alta sobre a fria; o vento sai da pressão com o giro do planeta e o atrito (alísios e ventos de oeste).</summary>
internal sealed class Circulation
{
    /// <summary>Meridianos somados de cada lado ao achar a zona de convergência (graus): a escala da monção.</summary>
    private const double ConvergenceSpanDeg = 18;

    public readonly double[] PressureHPa, U, V;

    /// <summary>Latitude da zona de convergência em cada coluna (graus).</summary>
    public readonly double[] ConvergenceLatDeg;

    private Circulation(double[] p, double[] u, double[] v, double[] itcz) { PressureHPa = p; U = u; V = v; ConvergenceLatDeg = itcz; }

    /// <summary>Largura da célula de Hadley (graus): Held e Hou (1980), φ = √(5·g·H·Δ ÷ 3·Ω²·a²). Na Terra ~30°, onde ficam os
    /// desertos; planeta que gira devagar tem uma célula só, até o polo.</summary>
    public static double HadleyEdgeDeg(PlanetGeography g, AtmosphereRules r)
    {
        double spin = g.Omega * g.RadiusM;
        double phi = Math.Sqrt(5.0 / 3.0 * r.GravityMs2 * r.TropopauseKm * 1000 * r.EquatorPoleContrast / (spin * spin));
        return Math.Clamp(phi * 180 / Math.PI, 5, 80);
    }

    /// <param name="seaLevelC">Temperatura do mês ao nível do mar.</param>
    public static Circulation Of(PlanetGeography g, AtmosphereRules r, double[] seaLevelC)
    {
        int w = g.Width, h = g.Height, n = g.Count;
        double hadley = HadleyEdgeDeg(g, r);
        var zonal = g.ZonalMean(seaLevelC);
        var itcz = ConvergenceLatitude(g, seaLevelC, hadley);
        double itczMean = 0;
        for (int c = 0; c < w; c++) itczMean += itcz[c] / w;

        var pressure = new double[n];
        double subpolar = hadley + (90 - hadley) * 0.55, shift = 0.3 * itczMean; // o cinturão todo segue o sol, mais devagar
        for (int col = 0; col < w; col++)
        {
            double centre = itcz[col], north = Math.Max(centre + 8, hadley + shift), south = Math.Min(centre - 8, -hadley + shift);
            for (int row = 0; row < h; row++)
            {
                double lat = g.LatitudeOf(row), p;
                if (lat >= centre)
                    p = lat < north ? Blend(r.EquatorialLowHPa, r.SubtropicalHighHPa, (lat - centre) / (north - centre))
                        : lat < subpolar + shift ? Blend(r.SubtropicalHighHPa, r.SubpolarLowHPa, (lat - north) / (subpolar + shift - north))
                        : Blend(r.SubpolarLowHPa, r.PolarHighHPa, (lat - subpolar - shift) / (90 - subpolar - shift));
                else
                    p = lat > south ? Blend(r.EquatorialLowHPa, r.SubtropicalHighHPa, (centre - lat) / (centre - south))
                        : lat > -subpolar + shift ? Blend(r.SubtropicalHighHPa, r.SubpolarLowHPa, (south - lat) / (south + subpolar - shift))
                        : Blend(r.SubpolarLowHPa, r.PolarHighHPa, (-subpolar + shift - lat) / (90 - subpolar + shift));
                pressure[row * w + col] = p;
            }
        }
        // baixa e alta térmicas: a anomalia em relação à média da latitude
        for (int row = 0; row < h; row++)
        {
            double fade = Math.Min(1, g.Cos[row] / 0.35); // perto do polo a volta inteira cabe numa só célula de ar
            for (int i = row * w; i < (row + 1) * w; i++) pressure[i] -= r.ThermalPressureHPaPerC * fade * (seaLevelC[i] - zonal[row]);
        }
        g.Smooth(pressure, 6);

        var u = new double[n];
        var v = new double[n];
        double scale = r.SurfacePressureHPa / 1013.25;
        double density = r.SurfacePressureHPa * 100 * r.MolarMassGPerMol / 1000 / (8.314 * 288);
        for (int row = 0; row < h; row++)
        {
            double f = g.Coriolis[row], dx = Math.Max(g.Dx[row], g.Dy * 0.2);
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col, up = row > 0 ? i - w : i, down = row < h - 1 ? i + w : i;
                double px = 100 * scale * (pressure[o + g.East(col)] - pressure[o + g.West(col)]) / (2 * dx) / density;
                double py = 100 * scale * (pressure[up] - pressure[down]) / ((row > 0 && row < h - 1 ? 2 : 1) * g.Dy) / density;
                double drag = 1e-5 * (g.Land[i] ? r.LandDragPer100Ks : r.OceanDragPer100Ks), d = drag * drag + f * f;
                u[i] = (-drag * px - f * py) / d;
                v[i] = (-drag * py + f * px) / d;
            }
        }
        g.Smooth(u, 1);
        g.Smooth(v, 1);
        for (int i = 0; i < n; i++) pressure[i] = r.SurfacePressureHPa + scale * pressure[i];
        return new Circulation(pressure, u, v, itcz);
    }

    /// <summary>De a até b em meia onda de cosseno (0 → 1).</summary>
    private static double Blend(double a, double b, double t) =>
        a + (b - a) * (1 - DeterministicMath.CosTurns(Math.Clamp(t, 0, 1) / 2)) / 2;

    /// <summary>A zona de convergência em cada coluna: o centro do ar mais quente dos trópicos nos meridianos em volta, puxado um
    /// pouco para o equador (sem giro o ar não sobe só no máximo da temperatura; a massa do mar segura).</summary>
    private static double[] ConvergenceLatitude(PlanetGeography g, double[] t, double hadley)
    {
        int w = g.Width, span = Math.Max(1, (int)Math.Round(ConvergenceSpanDeg / 360.0 * w));
        int r0 = g.RowOf(hadley + 5), r1 = g.RowOf(-hadley - 5);
        int rows = r1 - r0 + 1;
        // soma móvel por linha dos meridianos vizinhos
        var band = new double[rows * w];
        for (int k = 0; k < rows; k++)
        {
            int o = (r0 + k) * w;
            double sum = 0;
            for (int d = -span; d <= span; d++) sum += t[o + ((d % w) + w) % w];
            for (int col = 0; col < w; col++)
            {
                band[k * w + col] = sum / (2 * span + 1);
                sum += t[o + (col + span + 1) % w] - t[o + ((col - span) % w + w) % w];
            }
        }
        var lat = new double[w];
        for (int col = 0; col < w; col++)
        {
            double max = double.NegativeInfinity;
            for (int k = 0; k < rows; k++) max = Math.Max(max, band[k * w + col]);
            double sum = 0, weight = 0;
            for (int k = 0; k < rows; k++)
            {
                double x = Math.Max(0, band[k * w + col] - (max - 3)), q = x * x;
                sum += q * g.LatitudeOf(r0 + k); weight += q;
            }
            lat[col] = 0.8 * sum / Math.Max(1e-9, weight);
        }
        return lat;
    }
}
