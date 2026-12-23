using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: a chuva do mês pelo caminho da água no ar. Evapora do mar quente, o vento a carrega, chove onde o ar converge e
/// satura (zona de convergência, ciclones das latitudes médias, encosta de barlavento) e falta atrás da serra: a sombra de chuva e o
/// deserto dos 30° saem da conta, não de uma regra. Estado estacionário, a montante, por varreduras em quatro direções.</summary>
internal static class MoistureTransport
{
    /// <summary>Varreduras do mês: a primeira conta parte do zero, as outras da água do mês anterior.</summary>
    public const int FirstSweeps = 16, NextSweeps = 6;
    private const double Day = 86400;

    /// <summary>Água da coluna saturada (mm) pela temperatura do chão: pressão de vapor (Magnus) × 1,9 mm/hPa (a coluna saturada a
    /// 27 °C tem ~68 mm).</summary>
    public static double SaturatedColumnMm(double tempC) => 1.9 * VapourPressureHPa(tempC);

    public static double VapourPressureHPa(double tempC)
    {
        double t = Math.Clamp(tempC, -80, 60);
        return 6.112 * DeterministicMath.Exp(17.62 * t / (243.12 + t));
    }

    /// <param name="surfaceC">Temperatura do chão no mês (com a altitude).</param>
    /// <param name="storminess">Força dos ciclones (0–1): contraste de temperatura.</param>
    /// <param name="column">Água da coluna (mm): entra com o mês anterior, sai com a deste.</param>
    /// <param name="seaLevelC">Temperatura ao nível do mar no mês.</param>
    /// <returns>Chuva (mm/dia) e umidade relativa da coluna (0–1).</returns>
    public static (double[] RainMmPerDay, double[] Humidity) Month(PlanetGeography g, AtmosphereRules r, double[] seaLevelC,
        double[] surfaceC, double[] u, double[] v, double[] storminess, double[] column, int sweeps)
    {
        int w = g.Width, h = g.Height, n = g.Count;
        var saturated = new double[n];
        var onset = new double[n];
        var climb = new double[n];
        var evaporation = new double[n]; // mm/dia com o ar seco
        double[] east = new double[n], west = new double[n], north = new double[n], south = new double[n], leave = new double[n];
        var zonal = g.ZonalMean(seaLevelC);
        var overturning = g.ZonalMean(v);
        var demand = new double[n]; // mm/dia que o chão molhado evaporaria
        double pressure = r.SurfacePressureHPa;
        for (int row = 0; row < h; row++)
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col, e = o + g.East(col), we = o + g.West(col);
                // a coluna sobre a serra é mais seca, mas nem todo o ar sobe: 60% da queda da altitude
                saturated[i] = SaturatedColumnMm(surfaceC[i] + 0.4 * r.LapseRateCPerKm * Math.Max(0, g.ElevationM[i]) / 1000);
                if (column[i] <= 0) column[i] = 0.6 * saturated[i]; // primeira conta: parte de um ar comum
                double speed = Math.Sqrt(u[i] * u[i] + v[i] * v[i] + 25);
                // evaporação: ρ·C·|U|·q_sat, com q_sat = 0,622·e/p (kg/kg) e ρ do ar; mm/dia
                double density = pressure * 100 * r.MolarMassGPerMol / 1000 / (8.314 * (273.15 + Math.Max(-60, surfaceC[i])));
                double qsat = 0.622 * VapourPressureHPa(surfaceC[i]) / pressure;
                evaporation[i] = density * r.EvaporationCoefficient * 1e-3 * speed * qsat * Day * (g.Land[i] ? 0 : surfaceC[i] < -2 ? 0.1 : 1);
                demand[i] = r.LandEvaporationShare * density * r.EvaporationCoefficient * 1e-3 * speed * qsat * Day;

                // fluxos (1/dia) entre células: vento na face, a montante, e a mistura dos ciclones
                double eddy = r.EddyMoistureKm2PerS * 1e6 * (0.8 + storminess[i]);
                double dx = Math.Max(g.Dx[row], g.Dy * 0.35), area = g.Cos[row];
                double fe = (u[i] + u[e]) / 2, fw = (u[i] + u[we]) / 2;
                // perto do polo a célula é estreita: a mistura leste–oeste já é total, e o peso enorme só travaria a varredura
                double wide = Math.Max(g.Dx[row], g.Dy * 0.7), ke = eddy / (wide * wide), ky = eddy / (g.Dy * g.Dy);
                double inEast = Math.Max(0, -fe) / dx + ke, inWest = Math.Max(0, fw) / dx + ke;
                double outs = Math.Max(0, fe) / dx + Math.Max(0, -fw) / dx + 2 * ke;
                double inNorth = 0, inSouth = 0;
                if (row > 0)
                {
                    double fn = Meridional(r, (v[i] + v[i - w]) / 2, (overturning[row] + overturning[row - 1]) / 2), edge = g.CosEdge[row] / area;
                    inNorth = edge * (Math.Max(0, -fn) / g.Dy + ky);
                    outs += edge * (Math.Max(0, fn) / g.Dy + ky);
                }
                if (row < h - 1)
                {
                    double fs = Meridional(r, (v[i] + v[i + w]) / 2, (overturning[row] + overturning[row + 1]) / 2), edge = g.CosEdge[row + 1] / area;
                    inSouth = edge * (Math.Max(0, fs) / g.Dy + ky);
                    outs += edge * (Math.Max(0, -fs) / g.Dy + ky);
                }
                east[i] = Day * inEast; west[i] = Day * inWest; north[i] = Day * inNorth; south[i] = Day * inSouth; leave[i] = Day * outs;

                // onde a chuva começa: mais cedo com ciclone, com o ar convergindo e sobre chão mais quente que a volta do planeta (o ar
                // de cima tem quase a mesma temperatura em toda a latitude, então o chão quente convecta e o mar frio não); mais tarde
                // onde o ar desce (os 30°)
                double upV = row > 0 ? v[i - w] * g.Cos[row - 1] : 0, downV = row < h - 1 ? v[i + w] * g.Cos[row + 1] : 0;
                double divergence = ((u[e] - u[we]) / (2 * dx) + (upV - downV) / (2 * g.Dy * g.Cos[row])) * 1e6;
                onset[i] = Math.Clamp(r.RainOnsetHumidity - 0.09 * storminess[i] + r.SubsidenceDrying * Math.Clamp(divergence, -4, 4)
                    - r.ConvectionPerC * Math.Clamp(seaLevelC[i] - zonal[row], -8, 8), 0.3, 1);

                // subida pela encosta (m/s): o vento contra a inclinação do terreno, com a altitude do lado de onde ele vem
                double here = Math.Max(0, g.ElevationM[i]);
                double fromX = Math.Max(0, g.ElevationM[u[i] > 0 ? we : e]);
                int vy = v[i] > 0 ? (row < h - 1 ? i + w : i) : (row > 0 ? i - w : i);
                double fromY = Math.Max(0, g.ElevationM[vy]);
                double rise = Math.Abs(u[i]) * (here - fromX) / dx + Math.Abs(v[i]) * (here - fromY) / g.Dy;
                climb[i] = r.OrographicEfficiency * Math.Max(0, rise) / 2500 * Day; // altura de escala do vapor: 2,5 km
            }

        for (int sweep = 0; sweep < sweeps; sweep++)
        {
            bool down = (sweep & 1) == 0, right = (sweep & 2) == 0;
            for (int rr = 0; rr < h; rr++)
            {
                int row = down ? rr : h - 1 - rr, o = row * w;
                for (int cc = 0; cc < w; cc++)
                {
                    int col = right ? cc : w - 1 - cc, i = o + col;
                    double inflow = east[i] * column[o + g.East(col)] + west[i] * column[o + g.West(col)];
                    if (row > 0) inflow += north[i] * column[i - w];
                    if (row < h - 1) inflow += south[i] * column[i + w];
                    column[i] = Balance(r, g.Land[i] ? demand[i] : -1, inflow + evaporation[i], leave[i] + evaporation[i] / saturated[i], climb[i],
                        saturated[i], onset[i], column[i]);
                }
            }
        }

        var rain = new double[n];
        var humidity = new double[n];
        for (int i = 0; i < n; i++)
        {
            humidity[i] = Math.Min(1, column[i] / saturated[i]);
            rain[i] = Rain(r, column[i], saturated[i], onset[i], climb[i]);
        }
        return (rain, humidity);
    }

    /// <summary>Vento norte–sul que carrega a coluna: a parte média da volta (a célula de Hadley) devolve quase tudo por cima; o desvio
    /// (a monção, a borda da alta do oceano) é fundo e leva mais.</summary>
    private static double Meridional(AtmosphereRules r, double v, double mean) => r.MeridionalMoistureShare * mean + r.MonsoonMoistureShare * (v - mean);

    /// <summary>Chuva (mm/dia) da coluna: a 8ª potência da umidade relativa, e o que a encosta espreme (só do ar já úmido: o seco
    /// sobe sem chegar à nuvem).</summary>
    private static double Rain(AtmosphereRules r, double q, double saturated, double onset, double climb)
    {
        double x = q / (saturated * onset), x2 = x * x, x4 = x2 * x2, rh = q / saturated;
        return r.RainAtOnsetMmPerDay * x4 * x4 + climb * q * Math.Min(1, rh * rh);
    }

    /// <summary>A água em equilíbrio na célula: entra = sai + chuva que não volta. Em terra volta P·E ÷ (P + E), com E o que o chão
    /// molhado evaporaria (Budyko 1974): quase tudo no seco, metade na floresta. Newton, com piso.</summary>
    private static double Balance(AtmosphereRules r, double demand, double gain, double loss, double climb, double saturated, double onset, double q)
    {
        double scale = saturated * onset, a = r.RainAtOnsetMmPerDay, wet = climb / (saturated * saturated);
        if (q <= 0) q = Math.Min(scale, gain / Math.Max(1e-9, loss));
        for (int k = 0; k < 2; k++)
        {
            double x = q / scale, x2 = x * x, x4 = x2 * x2, x7 = x4 * x2 * x;
            double rain = a * x7 * x + wet * q * q * q, slope = 8 * a * x7 / scale + 3 * wet * q * q;
            if (demand >= 0)
            {
                double share = rain / (rain + demand + 1e-9); // parte da chuva que escorre para o rio
                slope *= share * (2 - share);
                rain *= share;
            }
            q = Math.Max(q * 0.2, q - (loss * q + rain - gain) / (loss + slope));
        }
        return Math.Min(q, saturated);
    }
}
