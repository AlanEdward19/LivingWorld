using LivingWorld.Domain.Atmosphere;

namespace LivingWorld.Domain.Ocean;

/// <summary>#312: as correntes de superfície que o vento e a forma das bacias fazem. A função de corrente ψ resolve o balanço de
/// Stommel (1948): atrito + variação do giro com a latitude = rotacional do vento, ψ = 0 na costa. Daí saem os giros e a corrente
/// forte na margem oeste da bacia (Golfo, Kuroshio) e a fria na leste (Canárias, Califórnia, Peru). A ressurgência é o transporte de
/// Ekman que o vento ao longo da costa empurra para fora.</summary>
internal sealed class OceanCirculation
{
    private const double SeaDensity = 1025, AirDrag = 1.4e-3;
    private const int MaxSweeps = 400;

    public readonly double[] U, V, UpwellingM2PerS;

    private OceanCirculation(double[] u, double[] v, double[] upwelling) { U = u; V = v; UpwellingM2PerS = upwelling; }

    public static OceanCirculation Of(PlanetGeography g, OceanRules r, double airDensity, double[] windU, double[] windV)
    {
        int w = g.Width, h = g.Height, n = g.Count;
        var tx = new double[n];
        var ty = new double[n];
        for (int i = 0; i < n; i++)
        {
            // rajada de 4 m/s somada em quadratura: a tensão do vento médio perde a dos dias de vento forte
            double speed = Math.Sqrt(windU[i] * windU[i] + windV[i] * windV[i] + 16);
            tx[i] = airDensity * AirDrag * speed * windU[i];
            ty[i] = airDensity * AirDrag * speed * windV[i];
        }

        var psi = Streamfunction(g, r, tx, ty);
        var u = new double[n];
        var v = new double[n];
        var upwelling = new double[n];
        for (int row = 1; row < h - 1; row++)
        {
            double f = g.Coriolis[row], fSafe = Math.Max(Math.Abs(f), 2.5e-5); // no equador (±10°) o Ekman não vale
            if (f < 0) fSafe = -fSafe;
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col;
                if (g.Land[i]) continue;
                int e = o + g.East(col), we = o + g.West(col);
                u[i] = -(psi[i - w] - psi[i + w]) / (2 * g.Dy) / r.GyreDepthM;
                v[i] = (psi[e] - psi[we]) / (2 * g.Dx[row]) / r.GyreDepthM;
                // transporte de Ekman (m²/s): 90° à direita do vento no norte, à esquerda no sul; conta a parte que sai da costa
                var (offX, offY) = Offshore(g, row, col);
                upwelling[i] = Math.Max(0, (ty[i] * offX - tx[i] * offY) / (SeaDensity * fSafe));
            }
        }
        return new OceanCirculation(u, v, upwelling);
    }

    /// <summary>Direção (unitária, leste e norte) da terra vizinha para o mar aberto; zero se a célula de mar não encosta em terra.</summary>
    internal static (double X, double Y) Offshore(PlanetGeography g, int row, int col)
    {
        double x = 0, y = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            int r = row + dy;
            if (r < 0 || r >= g.Height) continue;
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx | dy) == 0 || !g.Land[r * g.Width + (col + dx + g.Width) % g.Width]) continue;
                double weight = dx != 0 && dy != 0 ? 0.5 : 1;
                x -= weight * dx; y += weight * dy; // linha cresce para o sul
            }
        }
        double length = Math.Sqrt(x * x + y * y);
        return length < 1e-9 ? (0, 0) : (x / length, y / length);
    }

    /// <summary>ψ (m³/s): r·∇²ψ + β·∂ψ/∂x = rot(τ) ÷ ρ, com r = β · largura da corrente de margem.</summary>
    private static double[] Streamfunction(PlanetGeography g, OceanRules r, double[] tx, double[] ty)
    {
        int w = g.Width, h = g.Height;
        var psi = new double[g.Count];
        var curl = new double[g.Count];
        for (int row = 1; row < h - 1; row++)
            for (int col = 0, o = row * w; col < w; col++)
            {
                int i = o + col;
                double dTy = (ty[o + g.East(col)] - ty[o + g.West(col)]) / (2 * g.Dx[row]);
                double dTx = (tx[i - w] * g.Cos[row - 1] - tx[i + w] * g.Cos[row + 1]) / (2 * g.Dy * g.Cos[row]);
                curl[i] = (dTy - dTx) / SeaDensity;
            }
        double drag = 2 * g.Omega / g.RadiusM * 0.77 * r.BoundaryWidthKm * 1000; // β em ~40°, constante: o atrito não muda com a latitude
        for (int sweep = 0; sweep < MaxSweeps; sweep++)
        {
            double change = 0, largest = 0;
            for (int rr = 1; rr < h - 1; rr++)
            {
                int row = (sweep & 1) == 0 ? rr : h - 1 - rr, o = row * w;
                double kx = drag / (g.Dx[row] * g.Dx[row]), ky = drag / (g.Dy * g.Dy), beta = g.Beta[row] / g.Dx[row];
                double north = ky * g.CosEdge[row] / g.Cos[row], south = ky * g.CosEdge[row + 1] / g.Cos[row];
                double diagonal = 2 * kx + north + south + beta;
                for (int col = w - 1; col >= 0; col--) // de leste para oeste: o caminho da onda de Rossby
                {
                    int i = o + col;
                    if (g.Land[i]) continue;
                    double next = (kx * (psi[o + g.East(col)] + psi[o + g.West(col)]) + north * psi[i - w] + south * psi[i + w]
                        + beta * psi[o + g.East(col)] - curl[i]) / diagonal;
                    double relaxed = psi[i] + 1.4 * (next - psi[i]);
                    change = Math.Max(change, Math.Abs(relaxed - psi[i]));
                    largest = Math.Max(largest, Math.Abs(relaxed));
                    psi[i] = relaxed;
                }
            }
            if (change <= 1e-4 * largest) break;
        }
        return psi;
    }
}
