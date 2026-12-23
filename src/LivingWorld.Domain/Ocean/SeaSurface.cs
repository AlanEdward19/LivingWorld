using LivingWorld.Domain.Atmosphere;

namespace LivingWorld.Domain.Ocean;

/// <summary>#312: quanto a corrente e a ressurgência deixam o mar mais quente ou mais frio que o ar daquela latitude daria. O calor que
/// a corrente traz e a água fria que sobe se equilibram com a troca com o ar (Haney 1971) e a mistura dos redemoinhos do mar; na terra
/// da costa a anomalia chega pelo ar marítimo e some em poucas centenas de km.</summary>
internal static class SeaSurface
{
    private const double WaterHeat = 4.1e6; // J/m³/°C
    private const double EddyM2PerS = 1500;
    private const int MaxSweeps = 200;

    /// <param name="airC">Temperatura anual do ar ao nível do mar.</param>
    /// <returns>Anomalia (°C) por célula: no mar, a da água; na terra, a do ar marítimo.</returns>
    public static double[] Anomaly(PlanetGeography g, OceanRules r, OceanCirculation sea, double[] airC)
    {
        int w = g.Width, h = g.Height, n = g.Count;
        double heat = WaterHeat * r.GyreDepthM, inland = r.MarineAirKm * 1000 * r.MarineAirKm * 1000;
        var source = new double[n];
        double[] east = new double[n], west = new double[n], north = new double[n], south = new double[n], total = new double[n];
        for (int row = 0; row < h; row++)
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col, e = o + g.East(col), we = o + g.West(col), up = row > 0 ? i - w : i, down = row < h - 1 ? i + w : i;
                double dx = Math.Max(g.Dx[row], g.Dy * 0.2), dy = g.Dy;
                if (g.Land[i])
                {
                    // ar marítimo: decai com a distância da costa (comprimento MarineAirKm)
                    (east[i], west[i], north[i], south[i]) = (inland / (dx * dx), inland / (dx * dx), row > 0 ? inland / (dy * dy) : 0, row < h - 1 ? inland / (dy * dy) : 0);
                    total[i] = 1 + east[i] + west[i] + north[i] + south[i];
                    continue;
                }
                double mix = heat * EddyM2PerS, u = heat * sea.U[i] / dx, v = heat * sea.V[i] / dy;
                // a montante; na costa não entra água
                double ce = g.Land[e] ? 0 : Math.Max(0, -u), cw = g.Land[we] ? 0 : Math.Max(0, u);
                double cn = row == 0 || g.Land[up] ? 0 : Math.Max(0, -v), cs = row == h - 1 || g.Land[down] ? 0 : Math.Max(0, v);
                source[i] = ce * (airC[e] - airC[i]) + cw * (airC[we] - airC[i]) + cn * (airC[up] - airC[i]) + cs * (airC[down] - airC[i])
                    - WaterHeat * sea.UpwellingM2PerS[i] * r.UpwellingColderC / dy;
                east[i] = ce + (g.Land[e] ? 0 : mix / (dx * dx));
                west[i] = cw + (g.Land[we] ? 0 : mix / (dx * dx));
                north[i] = cn + (row == 0 || g.Land[up] ? 0 : mix / (dy * dy));
                south[i] = cs + (row == h - 1 || g.Land[down] ? 0 : mix / (dy * dy));
                // a água que sobe também se renova: não esfria além da que vem do fundo
                total[i] = r.AirSeaExchangeWm2PerC + WaterHeat * sea.UpwellingM2PerS[i] / dy + east[i] + west[i] + north[i] + south[i];
            }
        var t = new double[n];
        for (int sweep = 0; sweep < MaxSweeps; sweep++)
        {
            double change = 0;
            for (int rr = 0; rr < h; rr++)
            {
                int row = (sweep & 1) == 0 ? rr : h - 1 - rr, o = row * w;
                for (int cc = 0; cc < w; cc++)
                {
                    int col = (sweep & 2) == 0 ? cc : w - 1 - cc, i = o + col;
                    double sum = source[i] + east[i] * t[o + g.East(col)] + west[i] * t[o + g.West(col)];
                    if (row > 0) sum += north[i] * t[i - w];
                    if (row < h - 1) sum += south[i] * t[i + w];
                    double next = sum / total[i];
                    change = Math.Max(change, Math.Abs(next - t[i]));
                    t[i] = next;
                }
            }
            if (change < 0.01) break;
        }
        return t;
    }
}
