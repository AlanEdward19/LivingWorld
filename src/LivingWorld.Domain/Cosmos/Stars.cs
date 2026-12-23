using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>Uma estrela: posição em anos-luz a partir do centro da galáxia; massa, raio e luminosidade em unidades do Sol.
/// <see cref="Id"/> é o endereço (<see cref="StarAddress"/>), não um objeto guardado.</summary>
public readonly record struct Star(
    StarAddress Address, Vec3 PosLy, StarKind Kind, bool Giant, string Class, double MassSolar, double TempK, double RadiusSolar,
    double LuminositySolar, double AgeGyr, double AccretionPerYear, ulong Seed)
{
    public double MassKg => MassSolar * CosmosMath.SunMassKg;
    public double RadiusKm => RadiusSolar * CosmosMath.SunRadiusKm;
}

/// <summary>#688: o que a massa e a idade fazem de uma estrela. Puro.</summary>
public static class Stars
{
    /// <summary>A estrela do sorteio <paramref name="seed"/>: massa pela função de massa inicial, idade uniforme, estado pela vida.</summary>
    public static Star Generate(StellarRules r, MassLaw law, StarAddress address, Vec3 posLy, ulong seed)
    {
        ulong rng = seed;
        double birth = law.Sample(WorldRng.NextDouble(ref rng), out double lnBirth);
        double age = r.OldestGyr * WorldRng.NextDouble(ref rng);
        return Evolve(r, address, posLy, birth, lnBirth, age, ref rng) with { Seed = seed };
    }

    public static Star Evolve(StellarRules r, StarAddress address, Vec3 posLy, double birthMass, double ageGyr, ref ulong rng) =>
        Evolve(r, address, posLy, birthMass, CosmosMath.Log(birthMass), ageGyr, ref rng);

    // O logaritmo da massa já sai do sorteio: recebê-lo pronto é o que deixa um setor denso barato.
    private static Star Evolve(StellarRules r, StarAddress address, Vec3 posLy, double birthMass, double lnBirth, double ageGyr, ref ulong rng)
    {
        double luminosity = Power(r.Luminosity, birthMass, lnBirth), radius = Power(r.Radius, birthMass, lnBirth);
        double life = r.SunLifetimeGyr * birthMass / luminosity;
        if (ageGyr < life) return Shining(r, address, posLy, birthMass, luminosity, radius, ageGyr, giant: false);
        if (ageGyr < life * (1 + r.GiantLifetimeShare))
        {
            double brighter = CosmosMath.LogRange(ref rng, r.GiantMinBrightening, r.GiantMaxBrightening) / CosmosMath.Pow(birthMass, r.GiantMassDamping);
            luminosity *= Math.Max(1, brighter);
            double temp = CosmosMath.Range(ref rng, r.GiantMinTempK, r.GiantMaxTempK), t = temp / CosmosMath.SunTempK;
            return Shining(r, address, posLy, birthMass, luminosity, Math.Sqrt(luminosity) / (t * t), ageGyr, giant: true);
        }

        var remnant = r.Remnants[^1];
        for (int i = r.Remnants.Count - 1; i >= 0; i--) if (birthMass <= r.Remnants[i].UpToMass) remnant = r.Remnants[i];
        double mass = remnant.Factor * birthMass + remnant.Offset;
        return Remnant(r, address, posLy, remnant.Kind, mass, ageGyr, ageGyr - life * (1 + r.GiantLifetimeShare), ref rng);
    }

    public static Star Remnant(
        StellarRules r, StarAddress address, Vec3 posLy, StarKind kind, double mass, double ageGyr, double coolingGyr, ref ulong rng)
    {
        switch (kind)
        {
            case StarKind.WhiteDwarf:
                {
                    double radius = r.WhiteDwarfRadius / CosmosMath.Pow(mass, 1.0 / 3);
                    double temp = Math.Min(100_000, r.WhiteDwarfTempK / CosmosMath.Pow(Math.Max(coolingGyr, 1e-3), r.WhiteDwarfCooling));
                    return new Star(address, posLy, kind, false, "D", mass, temp, radius, Glow(radius, temp), ageGyr, 0, 0);
                }
            case StarKind.Neutron:
                {
                    double radius = r.NeutronRadiusKm / CosmosMath.SunRadiusKm;
                    return new Star(address, posLy, kind, false, "NS", mass, r.NeutronTempK, radius, Glow(radius, r.NeutronTempK), ageGyr, 0, 0);
                }
            default:
                {
                    double accretion = WorldRng.NextDouble(ref rng) < r.DiskChance
                        ? CosmosMath.LogRange(ref rng, r.MinAccretionPerYear, r.MaxAccretionPerYear) : 0;
                    return BlackHole(address, posLy, mass, ageGyr, accretion);
                }
        }
    }

    /// <summary>Buraco negro: o raio é o do horizonte; brilha só pelo disco (10% da massa que cai vira luz).</summary>
    public static Star BlackHole(StarAddress address, Vec3 posLy, double mass, double ageGyr, double accretionPerYear) =>
        new(address, posLy, StarKind.BlackHole, false, "BH", mass, 0, BlackHoles.HorizonKm(mass) / CosmosMath.SunRadiusKm,
            BlackHoles.DiskLuminositySolar(accretionPerYear), ageGyr, accretionPerYear, 0);

    private static Star Shining(StellarRules r, StarAddress address, Vec3 posLy, double mass, double luminosity, double radius, double age, bool giant)
    {
        double temp = CosmosMath.SunTempK * Math.Sqrt(Math.Sqrt(luminosity / (radius * radius)));
        return new Star(address, posLy, StarKind.Star, giant, ClassOf(r, temp), mass, temp, radius, luminosity, age, 0, 0);
    }

    public static string ClassOf(StellarRules r, double tempK)
    {
        foreach (var c in r.Classes) if (tempK >= c.MinTempK) return c.Name;
        return r.Classes[^1].Name;
    }

    /// <summary>Stefan–Boltzmann em unidades do Sol: L = R²·(T/T☉)⁴.</summary>
    public static double Glow(double radiusSolar, double tempK)
    {
        double t = tempK / CosmosMath.SunTempK;
        return radiusSolar * radiusSolar * t * t * t * t;
    }

    private static double Power(IReadOnlyList<MassPower> law, double mass, double lnMass)
    {
        var piece = law[^1];
        for (int i = law.Count - 1; i >= 0; i--) if (mass <= law[i].UpToMass) piece = law[i];
        return piece.Factor * CosmosMath.Exp(piece.Exponent * lnMass);
    }
}

/// <summary>#688: a função de massa inicial pronta para sortear: os trechos contínuos e a área de cada um (feita uma vez por universo).</summary>
public sealed class MassLaw
{
    private readonly record struct Piece(double Exponent, double Scale, double Low, double Seen, double End);

    private readonly Piece[] _pieces;
    private readonly double _lnMin, _lnMax, _total;

    public MassLaw(StellarRules r)
    {
        _lnMin = CosmosMath.Log(r.MinMass);
        _lnMax = CosmosMath.Log(r.InitialMass[^1].UpToMass);
        _pieces = new Piece[r.InitialMass.Count];
        double from = r.MinMass, scale = 1, seen = 0;
        for (int i = 0; i < _pieces.Length; i++)
        {
            double to = r.InitialMass[i].UpToMass, p = 1 - r.InitialMass[i].Exponent, low = CosmosMath.Pow(from, p);
            double end = seen + scale * (CosmosMath.Pow(to, p) - low) / p;
            _pieces[i] = new Piece(p, scale, low, seen, end);
            if (i + 1 < _pieces.Length) scale *= CosmosMath.Pow(to, r.InitialMass[i + 1].Exponent - r.InitialMass[i].Exponent);
            (from, seen) = (to, end);
        }
        _total = seen;
    }

    /// <summary>Massa ao nascer (solares, e o logaritmo dela) pelo inverso da distribuição acumulada.</summary>
    public double Sample(double u, out double lnMass)
    {
        double target = u * _total;
        int i = 0;
        while (i < _pieces.Length - 1 && target >= _pieces[i].End) i++;
        var piece = _pieces[i];
        double power = piece.Low + (target - piece.Seen) * piece.Exponent / piece.Scale;
        lnMass = Math.Clamp(CosmosMath.Log(power) / piece.Exponent, _lnMin, _lnMax);
        return CosmosMath.Exp(lnMass);
    }
}

/// <summary>#688: geometria de um buraco negro sem rotação (Schwarzschild): horizonte, última órbita estável, esfera de fótons, sombra e
/// o desvio da luz que a lente do cliente usa; disco fino de Shakura–Sunyaev para a temperatura.</summary>
public static class BlackHoles
{
    /// <summary>Raio do horizonte (km): 2GM/c².</summary>
    public static double HorizonKm(double massSolar)
    {
        double c = CosmosMath.LightSpeedKmS * 1000;
        return 2 * CosmosMath.G * massSolar * CosmosMath.SunMassKg / (c * c) / 1000;
    }

    public const double PhotonSphereHorizons = 1.5;
    public const double InnerDiskHorizons = 3;

    /// <summary>Raio da sombra vista de longe: √27/2 raios do horizonte.</summary>
    public const double ShadowHorizons = 2.598076211353316;

    /// <summary>Desvio da luz (graus) que passa a <paramref name="impactKm"/> do centro, longe do horizonte: 2·rs/b.</summary>
    public static double DeflectionDeg(double massSolar, double impactKm) => 2 * HorizonKm(massSolar) / impactKm * 360 / CosmosMath.TwoPi;

    /// <summary>Massa que cai por ano → luz, em unidades do Sol, com eficiência de 10%.</summary>
    public static double DiskLuminositySolar(double accretionPerYear)
    {
        double c = CosmosMath.LightSpeedKmS * 1000;
        return 0.1 * accretionPerYear * CosmosMath.SunMassKg / 31_557_600 * c * c / 3.828e26;
    }

    /// <summary>Pico de temperatura (K) do disco fino: 0,488·(3GMṁ ÷ 8πσr³)^¼ com r = a última órbita estável.</summary>
    public static double DiskPeakTempK(double massSolar, double accretionPerYear)
    {
        double r = InnerDiskHorizons * HorizonKm(massSolar) * 1000, mdot = accretionPerYear * CosmosMath.SunMassKg / 31_557_600;
        double flux = 3 * CosmosMath.G * massSolar * CosmosMath.SunMassKg * mdot / (4 * CosmosMath.TwoPi * 5.670374419e-8 * r * r * r);
        return 0.488 * Math.Sqrt(Math.Sqrt(flux));
    }
}
