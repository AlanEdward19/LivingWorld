using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): o planeta do mundo e a lua dele como corpos do cosmos, derivados de <see cref="PlanetRules"/> (#309), sem segunda
/// fonte: ano → semieixo (terceira lei), periélio e solstício → onde ele está na órbita, lunação e fase → a órbita da lua.
/// <para>O ano do calendário tem dias inteiros e É uma volta de estação (<see cref="PlanetAstronomy"/>), então pode ser mais curto que a
/// órbita (Terra: 360 × 365,25 dias). A diferença fica no eixo, que anda (precessão): o período sideral é o físico e a estação que o céu
/// mostra é a que o motor vive, para sempre.</para></summary>
public static class HomePlanet
{
    /// <summary>Longitude do sol, vista do planeta, no solstício de dezembro.</summary>
    private const double SolsticeDeg = 270;

    public static long DayMs(WorldCalendar calendar) => WorldMillis.FromHours(calendar.HoursPerDay);

    public static long YearMs(PlanetRules planet, WorldCalendar calendar) => (long)Math.Round(planet.YearDays * DayMs(calendar));

    /// <summary>Longitude média do sol, vista do planeta, no dia 0 do mundo (graus).</summary>
    private static double Sun0Deg(PlanetRules planet) => SolsticeDeg + 360 * planet.SolsticeLeadDays / planet.YearDays;

    public static CelestialBody World(
        PlanetaryRules rules, WorldBodySpec spec, string systemId, Star star, PlanetRules planet, WorldCalendar calendar, double siteLongitudeDeg)
    {
        double mass = spec.MassKg ?? SystemGenerator.RockyMassKg(rules, planet.RadiusKm);
        long year = YearMs(planet, calendar), seasons = WorldMillis.FromHours(calendar.HoursPerYear), day = DayMs(calendar);
        double m0 = -360 * planet.PerihelionDay / planet.YearDays, longitude0 = Sun0Deg(planet) - 180;
        var orbit = new KeplerOrbit(KeplerOrbit.SemiMajorAxisOf(year, star.MassKg + mass), planet.Eccentricity, 0, 0,
            Degrees(longitude0 - m0), Degrees(m0), year);

        // o eixo anda o que falta entre a volta da estação (calendário) e a da órbita
        long drift = seasons == year ? 0 : (long)Math.Round((double)seasons * year / (seasons - year));
        // meia-noite do lugar do mundo no instante 0: o sol médio está no meridiano oposto
        double sunFromNode0 = Sun0Deg(planet) - (Azimuth0Deg - 90);
        double rotation0 = sunFromNode0 - (siteLongitudeDeg + 180);
        long rotation = (long)Math.Round((double)day * seasons / (seasons + day));
        double g = CosmosMath.G * mass / (planet.RadiusKm * planet.RadiusKm * 1e6);
        var air = spec.Atmosphere ?? (spec.PressureKPa > 0
            ? Atmospheres.Build(rules, spec.PressureKPa, spec.SurfaceTempK, 28.97, g,
                [new("N2", 0.7808), new("O2", 0.2095), new("Ar", 0.0093), new("CO2", 0.0004)], ["#3a6fd8", "#a9c9f5", "#f2a36b"]) : null);
        return new CelestialBody($"{systemId}_{spec.Id}", null, BodyKind.Rocky, spec.Name, orbit, planet.RadiusKm, mass,
            new BodySpin(planet.AxialTiltDeg, Azimuth0Deg, drift, rotation, Degrees(rotation0)), air, spec.Rings);
    }

    /// <summary>Longitude para onde o polo norte se inclina no instante 0: a do sol no solstício de junho.</summary>
    private const double Azimuth0Deg = 90;

    public static CelestialBody? Moon(WorldBodySpec spec, CelestialBody world, PlanetRules planet, WorldCalendar calendar)
    {
        if (planet.Moon is not { } moon) return null;
        double dayMs = DayMs(calendar), sidereal = 1 / (1 / moon.SynodicPeriodDays + 1 / planet.YearDays);
        long period = (long)Math.Round(sidereal * dayMs);
        double longitude0 = Sun0Deg(planet) + 360 * moon.PhaseAtEpoch;
        var orbit = new KeplerOrbit(KeplerOrbit.SemiMajorAxisOf(period, world.MassKg + spec.MoonMassKg), spec.MoonEccentricity, spec.MoonInclinationDeg,
            Degrees(spec.MoonNodeDeg), Degrees(spec.MoonPeriapsisDeg), Degrees(longitude0 - spec.MoonNodeDeg - spec.MoonPeriapsisDeg), period,
            (long)Math.Round(spec.MoonNodePeriodDays * dayMs), (long)Math.Round(spec.MoonApsisPeriodDays * dayMs));
        // presa: a face de sempre olha o planeta (longitude média da lua + 180° no meridiano 0)
        return new CelestialBody($"{world.Id}_moon", world.Id, BodyKind.Moon, spec.MoonName, orbit, spec.MoonRadiusKm, spec.MoonMassKg,
            new BodySpin(0, 90, 0, period, Degrees(longitude0 + 180)), spec.MoonAtmosphere);
    }

    private static double Degrees(double deg) => CosmosMath.Wrap(deg / 360) * 360;

    /// <summary>Polo norte do corpo (vetor unitário na eclíptica) no instante.</summary>
    public static Vec3 Pole(BodySpin spin, long ms)
    {
        double az = AzimuthTurns(spin, ms), tilt = spin.TiltDeg / 360, s = DeterministicMath.SinTurns(tilt);
        return new Vec3(s * DeterministicMath.CosTurns(az), s * DeterministicMath.SinTurns(az), DeterministicMath.CosTurns(tilt));
    }

    private static double AzimuthTurns(BodySpin spin, long ms) =>
        spin.AzimuthDeg / 360 + (spin.AzimuthPeriodMs == 0 ? 0 : (double)(ms % spin.AzimuthPeriodMs) / spin.AzimuthPeriodMs);

    /// <summary>Latitude e longitude (graus) do ponto da superfície na direção <paramref name="direction"/> a partir do centro do corpo.</summary>
    public static (double Lat, double Lon) SurfacePoint(BodySpin spin, Vec3 direction, long ms)
    {
        var d = direction.Unit();
        var pole = Pole(spin, ms);
        double node = AzimuthTurns(spin, ms) - 0.25;
        var x = new Vec3(DeterministicMath.CosTurns(node), DeterministicMath.SinTurns(node), 0);
        var y = pole.Cross(x);
        double meridian = spin.Rotation0Deg / 360 + (spin.RotationMs == 0 ? 0 : (double)(ms % spin.RotationMs) / spin.RotationMs);
        return (CosmosMath.AsinTurns(d.Dot(pole)) * 360, CosmosMath.Signed(CosmosMath.Atan2Turns(d.Dot(y), d.Dot(x)) - meridian) * 360);
    }

    /// <summary>A vertical do lugar (vetor unitário na eclíptica): o contrário de <see cref="SurfacePoint"/>.</summary>
    public static Vec3 SurfaceNormal(BodySpin spin, double lat, double lon, long ms)
    {
        var pole = Pole(spin, ms);
        double node = AzimuthTurns(spin, ms) - 0.25;
        var x = new Vec3(DeterministicMath.CosTurns(node), DeterministicMath.SinTurns(node), 0);
        var y = pole.Cross(x);
        double angle = spin.Rotation0Deg / 360 + (spin.RotationMs == 0 ? 0 : (double)(ms % spin.RotationMs) / spin.RotationMs) + lon / 360;
        double c = DeterministicMath.CosTurns(lat / 360);
        return x * (c * DeterministicMath.CosTurns(angle)) + y * (c * DeterministicMath.SinTurns(angle)) + pole * DeterministicMath.SinTurns(lat / 360);
    }
}
