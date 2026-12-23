namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: ruído de gradiente em 2D, semeado, só com + − × ÷ (AD-108): valor contínuo e de derivada contínua, ~[−1, 1].</summary>
internal static class ReliefNoise
{
    // oito direções unitárias: sem seno nem cosseno
    private const double D = 0.7071067811865476;
    private static readonly double[] Gx = [1, D, 0, -D, -1, -D, 0, D];
    private static readonly double[] Gy = [0, D, 1, D, 0, -D, -1, -D];

    public static double At(double x, double y, ulong seed)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y);
        long ix = (long)fx, iy = (long)fy;
        double tx = x - fx, ty = y - fy;
        double sx = Fade(tx), sy = Fade(ty);
        double a = Corner(ix, iy, tx, ty, seed), b = Corner(ix + 1, iy, tx - 1, ty, seed);
        double c = Corner(ix, iy + 1, tx, ty - 1, seed), d = Corner(ix + 1, iy + 1, tx - 1, ty - 1, seed);
        double top = a + (b - a) * sx, bottom = c + (d - c) * sx;
        return (top + (bottom - top) * sy) * 1.4142135623730951;
    }

    /// <summary>Soma de oitavas (cada uma com o dobro da frequência e metade da altura), ~[−1, 1].</summary>
    public static double Fbm(double x, double y, ulong seed, int octaves)
    {
        double sum = 0, amp = 1, norm = 0;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * At(x, y, seed + (ulong)o * 0x9E3779B97F4A7C15UL);
            norm += amp;
            amp *= 0.5; x *= 2; y *= 2;
        }
        return sum / norm;
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

    private static double Corner(long ix, long iy, double dx, double dy, ulong seed)
    {
        ulong h = seed ^ unchecked((ulong)ix * 0x9E3779B97F4A7C15UL) ^ unchecked((ulong)iy * 0xC2B2AE3D27D4EB4FUL);
        h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
        int k = (int)((h ^ (h >> 31)) & 7);
        return Gx[k] * dx + Gy[k] * dy;
    }
}
