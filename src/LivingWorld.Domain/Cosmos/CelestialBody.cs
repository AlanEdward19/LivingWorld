namespace LivingWorld.Domain.Cosmos;

/// <summary>Eixo e rotação de um corpo. O polo norte aponta para a longitude <see cref="AzimuthDeg"/> da eclíptica, inclinado
/// <see cref="TiltDeg"/>; <see cref="AzimuthPeriodMs"/> é a precessão (0 = eixo parado, negativo = retrógrada). O meridiano 0 do corpo, no
/// instante 0, está <see cref="Rotation0Deg"/> à frente do nodo do equador (longitude <c>AzimuthDeg − 90</c>), que anda com o eixo; daí gira
/// uma volta em <see cref="RotationMs"/> (0 = parado).</summary>
public readonly record struct BodySpin(double TiltDeg, double AzimuthDeg, long AzimuthPeriodMs, long RotationMs, double Rotation0Deg);

/// <summary>#688: um corpo pronto, declarado ou gerado. <see cref="Id"/> é único no universo: <c>sistema_corpo</c>.</summary>
public sealed record CelestialBody(
    string Id, string? ParentId, BodyKind Kind, string? Name, KeplerOrbit Orbit, double RadiusKm, double MassKg, BodySpin Spin,
    Atmosphere? Atmosphere = null, RingSystem? Rings = null, double? AbsoluteMagnitude = null, Civilization? Civilization = null)
{
    /// <summary>Gravidade na superfície (m/s²).</summary>
    public double GravityMs2 => CosmosMath.G * MassKg / (RadiusKm * RadiusKm * 1e6);

    /// <summary>Velocidade de escape (km/s).</summary>
    public double EscapeKmS => EscapeOf(MassKg, RadiusKm);

    internal static double EscapeOf(double massKg, double radiusKm) => Math.Sqrt(2 * CosmosMath.G * massKg / (radiusKm * 1000)) / 1000;
}

/// <summary>Um sistema inteiro: estrela, corpos (o pai sempre antes do filho) e cinturões.</summary>
public sealed record PlanetarySystem(
    string Id, string? Name, Star Star, IReadOnlyList<CelestialBody> Bodies, IReadOnlyList<AsteroidBelt> Belts, PlanetaryRules Rules,
    double DiskOuterHorizons)
{
    public double HabitableInnerKm => HabitableKm(Rules, Star).Inner;
    public double HabitableOuterKm => HabitableKm(Rules, Star).Outer;

    /// <summary>A faixa em que a água fica líquida à volta de uma estrela (km).</summary>
    internal static (double Inner, double Outer) HabitableKm(PlanetaryRules r, Star star) =>
        (r.HabitableInnerAu * Math.Sqrt(star.LuminositySolar) * CosmosMath.AuKm, r.HabitableOuterAu * Math.Sqrt(star.LuminositySolar) * CosmosMath.AuKm);

    public CelestialBody? Find(string id)
    {
        foreach (var body in Bodies) if (body.Id == id) return body;
        return null;
    }

    /// <summary>Posição (km) em relação à estrela no instante.</summary>
    public Vec3 PositionKm(CelestialBody body, long ms)
    {
        var at = body.Orbit.PositionKm(ms);
        for (var parent = body.ParentId; parent is not null;)
        {
            var up = Find(parent);
            if (up is null) break;
            at += up.Orbit.PositionKm(ms);
            parent = up.ParentId;
        }
        return at;
    }

    /// <summary>Corpo que gira em volta da estrela e leva este junto (ele mesmo, se já é planeta).</summary>
    public CelestialBody PlanetOf(CelestialBody body)
    {
        while (body.ParentId is { } parent && Find(parent) is { } up) body = up;
        return body;
    }

    /// <summary>Luz que chega (Terra ao redor do Sol = 1), pela média da órbita: L ÷ a². Zero sem luz.</summary>
    public double Insolation(CelestialBody body)
    {
        double au = PlanetOf(body).Orbit.SemiMajorAxisKm / CosmosMath.AuKm;
        return Star.LuminositySolar / (au * au);
    }

    /// <summary>Temperatura de equilíbrio (K), com o albedo do dado e o calor espalhado pelo corpo todo.</summary>
    public double EquilibriumTempK(CelestialBody body) => Atmospheres.EquilibriumK(Rules, Insolation(body));
}

/// <summary>#688: que atmosfera um corpo segura, a altura de escala e as camadas.</summary>
public static class Atmospheres
{
    public static double EquilibriumK(PlanetaryRules r, double insolation) => 278.3 * Math.Sqrt(Math.Sqrt((1 - r.Albedo) * insolation));

    /// <summary>Altura de escala (km): RT ÷ (μg).</summary>
    public static double ScaleHeightKm(double tempK, double molarMassG, double gravity) =>
        CosmosMath.GasConstant * tempK / (molarMassG / 1000 * gravity) / 1000;

    /// <summary>A gravidade segura o gás: escape ≥ fator × velocidade térmica √(3RT/μ).</summary>
    public static bool Holds(PlanetaryRules r, double escapeKmS, double tempK, double molarMassG) =>
        escapeKmS >= r.RetentionFactor * Math.Sqrt(3 * CosmosMath.GasConstant * tempK / (molarMassG / 1000)) / 1000;

    public static Atmosphere Build(
        PlanetaryRules r, double pressureKPa, double surfaceK, double molarMassG, double gravity, IReadOnlyList<GasShare> gases, IReadOnlyList<string> colors)
    {
        double height = ScaleHeightKm(surfaceK, molarMassG, gravity), from = 0;
        var layers = new List<AtmosphereLayer>(r.Layers.Count);
        foreach (var layer in r.Layers)
        {
            double to = layer.UpToScaleHeights * height;
            layers.Add(new AtmosphereLayer(layer.Id, from, to, surfaceK * layer.TempRatio));
            from = to;
        }
        return new Atmosphere(pressureKPa, surfaceK, height, gases, colors, layers);
    }
}
