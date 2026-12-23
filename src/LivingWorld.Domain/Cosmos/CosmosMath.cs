using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>Vetor no espaço (km dentro de um sistema, anos-luz na galáxia).</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    public Vec3 Unit() => Length is > 0 and var l ? this * (1 / l) : new Vec3(0, 0, 1);
}

/// <summary>#688 (ADR-0067): constantes publicadas e a conta que o cosmos usa além de <see cref="DeterministicMath"/>: só + − × ÷ e
/// raiz (AD-108), para o mesmo universo sair em qualquer máquina. Ângulos em voltas. Constantes: CODATA 2018 e IAU 2015.</summary>
public static class CosmosMath
{
    public const double G = 6.67430e-11; // m³ kg⁻¹ s⁻²
    public const double LightSpeedKmS = 299_792.458;
    public const double AuKm = 149_597_870.7;
    public const double LightYearKm = 9.4607304725808e12;
    public const double SunMassKg = 1.98841e30;
    public const double SunRadiusKm = 695_700;
    public const double SunTempK = 5772;
    public const double EarthMassKg = 5.9722e24;
    public const double EarthRadiusKm = 6371;
    public const double GasConstant = 8.314462618;
    public const double TwoPi = 6.283185307179586;

    private const double Ln2 = 0.6931471805599453;

    // 1/n! (n = 13..0) e 1/(2k+1) (k = 10..0): divisões do IEEE, iguais em qualquer máquina
    private static readonly double[] ExpTerms = Reciprocals(13, static n => { double f = 1; for (int i = 2; i <= n; i++) f *= i; return f; });
    private static readonly double[] LogTerms = Reciprocals(10, static k => 2 * k + 1);

    private static double[] Reciprocals(int last, Func<int, double> of) => [.. Enumerable.Range(0, last + 1).Select(i => 1 / of(last - i))];

    /// <summary>Exponencial de <see cref="DeterministicMath.Exp"/> com a série curta e sem divisão (erro relativo &lt; 1e-14): um setor
    /// denso faz milhares por pergunta. Só <c>+ − ×</c> e bits, então também é igual em toda máquina.</summary>
    public static double Exp(double x)
    {
        if (!(x > -700)) return double.IsNaN(x) ? x : 0;
        if (x > 700) return double.PositiveInfinity;
        double k = Math.Round(x * (1 / Ln2)), r = x - k * Ln2, sum = 0;
        foreach (double term in ExpTerms) sum = sum * r + term;
        return sum * BitConverter.Int64BitsToDouble((long)((int)k + 1023) << 52);
    }

    /// <summary>Logaritmo natural de número positivo normal, com a série curta (erro relativo &lt; 1e-14).</summary>
    public static double Log(double x)
    {
        if (!(x > 0) || double.IsInfinity(x)) return DeterministicMath.Log(x);
        long bits = BitConverter.DoubleToInt64Bits(x);
        int exponent = (int)((bits >> 52) & 0x7FF) - 1023;
        double m = BitConverter.Int64BitsToDouble((bits & 0x000FFFFFFFFFFFFFL) | 0x3FF0000000000000L);
        if (m > 1.4142135623730951) { m *= 0.5; exponent++; }
        double s = (m - 1) / (m + 1), s2 = s * s, sum = 0;
        foreach (double term in LogTerms) sum = sum * s2 + term;
        return exponent * Ln2 + 2 * s * sum;
    }

    public static double Pow(double x, double y) => x <= 0 ? 0 : Exp(y * Log(x));

    public static double Log10(double x) => Log(x) / 2.302585092994046;

    /// <summary>Resto em [0, 1): um ângulo em voltas.</summary>
    public static double Wrap(double turns) => turns - Math.Floor(turns);

    /// <summary>Ângulo em voltas em [−0,5, 0,5).</summary>
    public static double Signed(double turns) => Wrap(turns + 0.5) - 0.5;

    /// <summary>Arco-tangente em voltas, em (−0,25, 0,25): três meias-voltas do argumento e a série.</summary>
    public static double AtanTurns(double x)
    {
        for (int i = 0; i < 3; i++) x /= 1 + Math.Sqrt(1 + x * x);
        double x2 = x * x, sum = 0;
        for (int k = 14; k >= 0; k--) sum = 1.0 / (2 * k + 1) - x2 * sum;
        return 8 * x * sum / TwoPi;
    }

    /// <summary>Ângulo do ponto (x, y) em voltas, em [0, 1).</summary>
    public static double Atan2Turns(double y, double x)
    {
        if (x == 0 && y == 0) return 0;
        double t = Math.Abs(x) >= Math.Abs(y) ? AtanTurns(y / x) + (x < 0 ? 0.5 : 0) : (y > 0 ? 0.25 : -0.25) - AtanTurns(x / y);
        return Wrap(t);
    }

    public static double AsinTurns(double s)
    {
        s = Math.Clamp(s, -1, 1);
        double c = Math.Sqrt(1 - s * s);
        return c == 0 ? (s > 0 ? 0.25 : -0.25) : AtanTurns(s / c);
    }

    /// <summary>Mistura determinística de chaves num estado de RNG (<see cref="WorldRng.NextDouble(ref ulong)"/>).</summary>
    public static ulong Mix(ulong seed, long key)
    {
        ulong z = seed ^ unchecked((ulong)key * 0x9E3779B97F4A7C15UL + 0xD1B54A32D192ED03UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Sorteio uniforme em [min, max).</summary>
    public static double Range(ref ulong state, double min, double max) => min + (max - min) * WorldRng.NextDouble(ref state);

    /// <summary>Sorteio uniforme no logaritmo, em [min, max).</summary>
    public static double LogRange(ref ulong state, double min, double max) =>
        min * Pow(max / min, WorldRng.NextDouble(ref state));

    /// <summary>Contagem de Poisson: inversão para média pequena, normal (soma de doze uniformes) arredondada para média grande.</summary>
    public static int Poisson(ref ulong state, double mean)
    {
        if (!(mean > 0)) return 0;
        if (mean > 60)
        {
            double normal = -6;
            for (int i = 0; i < 12; i++) normal += WorldRng.NextDouble(ref state);
            return Math.Max(0, (int)Math.Round(mean + normal * Math.Sqrt(mean)));
        }
        double limit = Exp(-mean), p = 1;
        int k = -1;
        do { k++; p *= WorldRng.NextDouble(ref state); } while (p > limit);
        return k;
    }
}
