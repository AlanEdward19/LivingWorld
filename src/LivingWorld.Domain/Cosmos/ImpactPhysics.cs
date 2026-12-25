namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: a física de um impacto (Collins, Melosh e Marcus 2005, "Earth Impact Effects Program"): energia, cratera, sobrepressão e calor
/// por distância, e a poeira que esfria o planeta. Puro; as curvas de dano são dado (<see cref="ImpactEffectRules"/>).</summary>
public static class ImpactPhysics
{
    public const double JoulesPerMt = 4.184e15;

    /// <summary>Metade da massa de uma esfera de 1 m de diâmetro e densidade 1, para ½·m·v².</summary>
    private const double SphereHalf = CosmosMath.TwoPi / 24;

    public static double EnergyMt(double diameterM, double densityKgM3, double speedKmS) =>
        SphereHalf * densityKgM3 * diameterM * diameterM * diameterM * speedKmS * speedKmS * 1e6 / JoulesPerMt;

    public static double DiameterM(double energyMt, double densityKgM3, double speedKmS) =>
        CosmosMath.Pow(energyMt * JoulesPerMt / (SphereHalf * densityKgM3 * speedKmS * speedKmS * 1e6), 1.0 / 3);

    /// <summary>Velocidade ao tocar o ar: a de longe mais a queda no poço do planeta.</summary>
    public static double EntryVelocityKmS(double farVelocityKmS, double escapeKmS) => Math.Sqrt(farVelocityKmS * farVelocityKmS + escapeKmS * escapeKmS);

    /// <summary>Diâmetro final da cratera (km) em rocha, a 45°; acima de 3,2 km (na gravidade da Terra) ela desaba e alarga.</summary>
    public static double CraterKm(double diameterM, double densityKgM3, double speedKmS, double gravity)
    {
        double transient = 1.161 * CosmosMath.Pow(densityKgM3 / 2500, 1.0 / 3) * CosmosMath.Pow(diameterM, 0.78) * CosmosMath.Pow(speedKmS * 1000, 0.44)
            * CosmosMath.Pow(gravity, -0.22) * 0.8909 / 1000; // 0,8909 = sen(45°)^⅓
        double complex = 3.2 * 9.81 / gravity, simple = 1.25 * transient;
        return simple < complex ? simple : 1.17 * CosmosMath.Pow(transient, 1.13) / CosmosMath.Pow(complex, 0.13);
    }

    /// <summary>#904: a cova (km) do que chega ao chão já sem a velocidade do espaço: a pedra pequena, freada pelo ar, cai à velocidade limite
    /// (esfera, ar ao nível do mar); quem vem com motor, a <see cref="BrakedKmS"/>.</summary>
    public static double PitKm(double diameterM, double densityKgM3, double gravity, bool braked = false) =>
        CraterKm(diameterM, densityKgM3, braked ? BrakedKmS : Math.Sqrt(4 * diameterM * densityKgM3 * gravity / (3 * SphereDrag * AirKgM3)) / 1000, gravity);

    /// <summary>Um pouso duro: 30 m/s. E a densidade de um casco oco, com o vazio de dentro.</summary>
    private const double BrakedKmS = 0.03, SphereDrag = 0.47, AirKgM3 = 1.225;
    public const double HullKgM3 = 400;

    /// <summary>Sobrepressão do pico (kPa) no chão a <paramref name="distanceKm"/>, para uma explosão na superfície.</summary>
    public static double PressureKPa(double energyMt, double distanceKm)
    {
        double scaled = Math.Max(1, distanceKm * 1000 / CosmosMath.Pow(energyMt * 1000, 1.0 / 3)), ratio = 290 / scaled;
        return 75 * ratio / 4 * (1 + 3 * CosmosMath.Pow(ratio, 1.3));
    }

    /// <summary>Calor recebido (kJ/m²) já dividido por E^(1/6): comparável com os limites de 1 Mt. Zero com a bola de fogo atrás do horizonte.</summary>
    public static double HeatKJ(ImpactEffectRules r, double energyMt, double distanceKm, double planetRadiusKm)
    {
        double joules = energyMt * JoulesPerMt, meters = Math.Max(1, distanceKm * 1000);
        double fireballKm = 0.002 * CosmosMath.Pow(joules, 1.0 / 3) / 1000;
        double hidden = planetRadiusKm * (1 / Math.Max(1e-6, Domain.Shared.DeterministicMath.CosTurns(Math.Min(0.249, distanceKm / planetRadiusKm / CosmosMath.TwoPi))) - 1);
        if (hidden >= fireballKm) return 0;
        double flux = r.LuminousShare * joules / (CosmosMath.TwoPi * meters * meters) / 1000;
        return flux * (1 - hidden / fireballKm) / CosmosMath.Pow(energyMt, 1.0 / 6);
    }

    /// <summary>Lê a curva: antes do primeiro ponto, o valor dele; entre pontos, reta no logaritmo de <c>At</c>.</summary>
    public static double Curve(IReadOnlyList<CurvePoint> points, double at)
    {
        if (points.Count == 0) return 0;
        if (at <= points[0].At) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (at < b.At) return a.Value + (b.Value - a.Value) * CosmosMath.Log(at / a.At) / CosmosMath.Log(b.At / a.At);
        }
        return points[^1].Value;
    }

    /// <summary>Quanto a poeira esfria a média do dia (°C) <paramref name="days"/> depois, para o auge dado: sobe em semanas, assenta em anos.</summary>
    public static double DustCooling(ImpactEffectRules r, double peakC, double days) =>
        days <= 0 ? 0 : peakC * (1 - CosmosMath.Exp(-days / r.DustOnsetDays)) * CosmosMath.Exp(-days / r.DustDecayDays);

    /// <summary>Distância pelo chão (km) entre dois pontos de um planeta.</summary>
    public static double GroundKm(double radiusKm, double latA, double lonA, double latB, double lonB)
    {
        static Vec3 At(double lat, double lon)
        {
            double c = Domain.Shared.DeterministicMath.CosTurns(lat / 360);
            return new Vec3(c * Domain.Shared.DeterministicMath.CosTurns(lon / 360), c * Domain.Shared.DeterministicMath.SinTurns(lon / 360), Domain.Shared.DeterministicMath.SinTurns(lat / 360));
        }
        var (a, b) = (At(latA, lonA), At(latB, lonB));
        return CosmosMath.Atan2Turns(a.Cross(b).Length, a.Dot(b)) * CosmosMath.TwoPi * radiusKm;
    }
}
