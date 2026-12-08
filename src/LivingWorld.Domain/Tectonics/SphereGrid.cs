using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Tectonics;

/// <summary>#310: a grade de latitude × longitude sobre a esfera: vetor unitário de cada célula, vizinhos (8, a longitude dá a
/// volta), comprimento das arestas em km, distância pela grade (Dijkstra de várias fontes, desempate pelo índice) e ruído suave
/// 3D por semente. Só + − × ÷, raiz e o seno/cosseno de <see cref="DeterministicMath"/> (AD-108).</summary>
internal sealed class SphereGrid
{
    public int Width { get; }
    public int Height { get; }
    public double RadiusKm { get; }
    public readonly double[] X, Y, Z;

    public SphereGrid(int width, int height, double radiusKm)
    {
        Width = width; Height = height; RadiusKm = radiusKm;
        int n = width * height;
        X = new double[n]; Y = new double[n]; Z = new double[n];
        for (int row = 0; row < height; row++)
        {
            double latTurns = (90.0 - (row + 0.5) * 180.0 / height) / 360.0;
            double cosLat = DeterministicMath.CosTurns(latTurns), sinLat = DeterministicMath.SinTurns(latTurns);
            for (int col = 0; col < width; col++)
            {
                double lonTurns = (-180.0 + (col + 0.5) * 360.0 / width) / 360.0;
                int i = row * width + col;
                X[i] = cosLat * DeterministicMath.CosTurns(lonTurns);
                Y[i] = cosLat * DeterministicMath.SinTurns(lonTurns);
                Z[i] = sinLat;
            }
        }
    }

    public int Count => Width * Height;

    /// <summary>Peso de área da linha (cos da latitude do centro).</summary>
    public static double RowAreaWeight(int row, int height) =>
        DeterministicMath.CosTurns((90.0 - (row + 0.5) * 180.0 / height) / 360.0);

    /// <summary>Área da célula (km²): a faixa de latitude dividida pelas colunas, pelo cos da latitude do centro.</summary>
    public double CellAreaKm2(int i)
    {
        double band = Math.PI * RadiusKm / Height, ring = 2 * Math.PI * RadiusKm / Width;
        return band * ring * RowAreaWeight(i / Width, Height);
    }

    /// <summary>Os até 8 vizinhos (sem passar do polo); devolve quantos escreveu em <paramref name="into"/>.</summary>
    public int Neighbors(int i, Span<int> into, bool diagonals = true)
    {
        int row = i / Width, col = i % Width, count = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            int r = row + dy;
            if (r < 0 || r >= Height) continue;
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((dx == 0 && dy == 0) || (!diagonals && dx != 0 && dy != 0)) continue;
                int c = col + dx;
                if (c < 0) c += Width; else if (c >= Width) c -= Width;
                into[count++] = r * Width + c;
            }
        }
        return count;
    }

    /// <summary>Distância (km) entre os centros de duas células pela corda (erro &lt; 0,02% numa aresta de 2°).</summary>
    public double EdgeKm(int a, int b)
    {
        double dx = X[a] - X[b], dy = Y[a] - Y[b], dz = Z[a] - Z[b];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz) * RadiusKm;
    }

    public double Dot(int i, double x, double y, double z) => X[i] * x + Y[i] * y + Z[i] * z;

    /// <summary>Distância pela grade (km) a partir das fontes (célula, distância inicial, id da fonte), até <paramref name="maxKm"/>.
    /// <paramref name="canEnter"/>(fonte, célula) restringe por onde a frente anda (ex.: só a placa da fonte). Sem alcance:
    /// distância +∞ e fonte −1. Determinístico: a fila desempata pela célula.</summary>
    public (double[] Dist, int[] Source) Distance(IEnumerable<(int Cell, double D0, int Source)> sources, double maxKm,
        Func<int, int, bool>? canEnter = null)
    {
        var dist = new double[Count];
        var src = new int[Count];
        Array.Fill(dist, double.PositiveInfinity);
        Array.Fill(src, -1);
        var queue = new PriorityQueue<int, (double D, int Cell)>(Comparer<(double D, int Cell)>.Create(
            (a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Cell.CompareTo(b.Cell)));
        foreach (var (cell, d0, source) in sources)
        {
            if (d0 > maxKm || d0 > dist[cell] || (d0 == dist[cell] && source >= src[cell])) continue;
            dist[cell] = d0; src[cell] = source;
            queue.Enqueue(cell, (d0, cell));
        }
        Span<int> nb = stackalloc int[8];
        while (queue.TryDequeue(out int cell, out var key))
        {
            if (key.D > dist[cell]) continue;
            int n = Neighbors(cell, nb);
            for (int k = 0; k < n; k++)
            {
                int next = nb[k];
                if (canEnter is not null && !canEnter(src[cell], next)) continue;
                double d = key.D + EdgeKm(cell, next);
                if (d > maxKm || d > dist[next] || (d == dist[next] && src[cell] >= src[next])) continue;
                dist[next] = d; src[next] = src[cell];
                queue.Enqueue(next, (d, next));
            }
        }
        return (dist, src);
    }

    /// <summary>Ruído suave 3D (valor, três oitavas) na célula, ~[−1, 1], com escala em km.</summary>
    public double Noise(int i, ulong seed, double scaleKm)
    {
        double f = RadiusKm / scaleKm, sum = 0, amp = 1, norm = 0;
        for (int octave = 0; octave < 3; octave++)
        {
            sum += amp * ValueNoise(X[i] * f, Y[i] * f, Z[i] * f, seed + (ulong)octave * 0x9E3779B97F4A7C15UL);
            norm += amp; amp *= 0.5; f *= 2;
        }
        return sum / norm;
    }

    private static double ValueNoise(double x, double y, double z, ulong seed)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y), fz = Math.Floor(z);
        long ix = (long)fx, iy = (long)fy, iz = (long)fz;
        double tx = Smooth(x - fx), ty = Smooth(y - fy), tz = Smooth(z - fz);
        double Lattice(long a, long b, long c)
        {
            ulong s = seed ^ unchecked((ulong)a * 0x9E3779B97F4A7C15UL) ^ unchecked((ulong)b * 0xC2B2AE3D27D4EB4FUL)
                ^ unchecked((ulong)c * 0x165667B19E3779F9UL);
            return WorldRng.NextDouble(ref s) * 2 - 1;
        }
        double Lerp(double a, double b, double t) => a + (b - a) * t;
        double x00 = Lerp(Lattice(ix, iy, iz), Lattice(ix + 1, iy, iz), tx);
        double x10 = Lerp(Lattice(ix, iy + 1, iz), Lattice(ix + 1, iy + 1, iz), tx);
        double x01 = Lerp(Lattice(ix, iy, iz + 1), Lattice(ix + 1, iy, iz + 1), tx);
        double x11 = Lerp(Lattice(ix, iy + 1, iz + 1), Lattice(ix + 1, iy + 1, iz + 1), tx);
        return Lerp(Lerp(x00, x10, ty), Lerp(x01, x11, ty), tz);
    }

    /// <summary>Curva suave 3t² − 2t³ em [0, 1].</summary>
    public static double Smooth(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

    /// <summary>Perfil que cai de 1 (no limite) a 0 (na meia-largura), suave.</summary>
    public static double Falloff(double d, double halfWidth) => halfWidth <= 0 ? 0 : 1 - Smooth(d / halfWidth);
}
