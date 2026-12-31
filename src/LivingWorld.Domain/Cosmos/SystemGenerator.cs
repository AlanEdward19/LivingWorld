using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (ADR-0067): os corpos de um sistema a partir da semente da estrela e do dado de <see cref="PlanetaryRules"/>. Puro: a mesma
/// estrela dá sempre os mesmos corpos.</summary>
public static class SystemGenerator
{
    /// <param name="keepClear">Órbita já ocupada (o planeta do mundo): nenhum corpo gerado fica a menos de uma razão mínima dela.</param>
    public static (List<CelestialBody> Bodies, List<AsteroidBelt> Belts) Generate(
        PlanetaryRules r, string systemId, Star star, ulong seed, double keepClearKm = 0)
    {
        var (drafts, faint) = (new List<Draft>(), new List<BeltDraft>());
        var (rng, previous) = Sketch(r, star, seed, keepClearKm, double.MaxValue, drafts, faint);
        var bodies = new List<CelestialBody>(drafts.Count);
        foreach (var d in drafts) bodies.Add(d.Body(r, systemId));
        var belts = new List<AsteroidBelt>();
        foreach (var b in faint) belts.Add(b.Belt($"{systemId}_belt{belts.Count + 1}"));
        if (bodies.Count > 0 && WorldRng.NextDouble(ref rng) < r.BeltChance)
            belts.Add(Belt(r, "ice", Math.Max(previous, 1) * r.Fine.IceBeltShare.Min, Math.Max(previous, 1) * r.Fine.IceBeltShare.Max, ref rng).Belt($"{systemId}_belt{belts.Count + 1}"));
        Comets(r, systemId, star, bodies, ref rng);
        belts.RemoveAll(b => b.InnerKm >= b.OuterKm);
        return (bodies, belts);
    }

    /// <summary>Um corpo em números, antes de virar registro: o mesmo sorteio serve ao sistema montado e a quem só pergunta se há gente nele.</summary>
    private readonly record struct Draft(
        int Planet, int Moon, BodyKind Kind, KeplerOrbit Orbit, double RadiusKm, double MassKg, BodySpin Spin, AirDraft Air, RingSystem? Rings, double PlanetAxisKm)
    {
        public CelestialBody Body(PlanetaryRules r, string systemId)
        {
            string planet = $"{systemId}_{Planet}";
            var body = Moon == 0 ? new CelestialBody(planet, null, Kind, null, Orbit, RadiusKm, MassKg, Spin, Rings: Rings)
                : new CelestialBody($"{planet}_{Moon}", planet, Kind, null, Orbit, RadiusKm, MassKg, Spin);
            return Air.Type is not { } type ? body
                : body with { Atmosphere = Atmospheres.Build(r, Air.PressureKPa, Air.SurfaceK, type.MolarMassG, body.GravityMs2, type.Composition, type.Colors) };
        }
    }

    /// <summary>O ar sorteado; sem tipo = corpo nu.</summary>
    private readonly record struct AirDraft(AtmosphereType? Type, double PressureKPa, double SurfaceK);

    private readonly record struct BeltDraft(string Kind, double InnerKm, double OuterKm, double InclinationDeg, int Count, uint Seed)
    {
        public AsteroidBelt Belt(string id) => new(id, Kind, InnerKm, OuterKm, InclinationDeg, Count, Seed);
    }

    /// <summary>Os planetas e as luas até <paramref name="upToKm"/>, e os cinturões entre eles. Devolve o sorteio e a última órbita, de onde seguem o
    /// cinturão de gelo e os cometas.</summary>
    private static (ulong Rng, double PreviousKm) Sketch(
        PlanetaryRules r, Star star, ulong seed, double keepClearKm, double upToKm, List<Draft> bodies, List<BeltDraft> belts)
    {
        ulong rng = CosmosMath.Mix(seed, 0x9A);
        double light = Math.Sqrt(Math.Max(star.LuminositySolar, 1e-6)), innermost = Innermost(star);
        double a = FirstOrbit(r, star, ref rng), previous = 0;
        int count = Math.Min(r.MaxPlanets, CosmosMath.Poisson(ref rng, r.MeanPlanets));
        for (int i = 0; i < count; i++, previous = a, a *= CosmosMath.Range(ref rng, r.SpacingMin, r.SpacingMax))
        {
            if (a > upToKm) break;
            ulong own = CosmosMath.Mix(seed, 100 + i);
            if (a < innermost || (keepClearKm > 0 && a > keepClearKm / r.SpacingMin && a < keepClearKm * r.SpacingMin)) continue;
            var planet = Planet(r, i + 1, star, a, a > r.SnowLineAu * light * CosmosMath.AuKm, ref own);
            // antes de um gigante, a faixa em que nada se junta: o cinturão de asteroides
            if (planet.Kind == BodyKind.GasGiant && previous > innermost && belts.Count == 0 && WorldRng.NextDouble(ref own) < r.BeltChance)
                belts.Add(Belt(r, "asteroid", previous * r.Fine.AsteroidBeltShare.Min, a * r.Fine.AsteroidBeltShare.Max, ref own));
            bodies.Add(planet);
            Moons(r, planet, star, bodies, ref own);
        }
        return (rng, previous);
    }

    /// <summary>Gigante, anã branca e resto de supernova: o que orbitava mais perto que a estrela inchada não sobrou.</summary>
    private static double Innermost(Star star) => Math.Max(3 * star.RadiusKm, star.Kind == StarKind.Star ? 0 : 2 * CosmosMath.AuKm);

    private static double FirstOrbit(PlanetaryRules r, Star star, ref ulong rng) =>
        CosmosMath.LogRange(ref rng, r.FirstOrbitMinAu, r.FirstOrbitMaxAu) * Math.Sqrt(star.MassSolar) * CosmosMath.AuKm;

    [ThreadStatic] private static (List<Draft> Bodies, List<BeltDraft> Belts)? _sketch;

    /// <summary>#697: há gente em algum corpo gerado desta estrela? A mesma resposta do sistema montado, sem montar nada: só os corpos até o fim da
    /// zona habitável são sorteados, em listas reaproveitadas.</summary>
    public static bool HasPeople(PlanetaryRules r, LifeRules life, Star star)
    {
        var (inner, outer) = PlanetarySystem.HabitableKm(r, star);
        var (bodies, belts) = _sketch ??= ([], []);
        bodies.Clear();
        belts.Clear();
        Sketch(r, star, star.Seed, 0, outer, bodies, belts);
        for (int i = 0; i < bodies.Count; i++)
            if (bodies[i] is var d && d.PlanetAxisKm >= inner && d.PlanetAxisKm <= outer && d.Air.Type is { } type
                && Civilizations.Habitable(life, star, d.Kind, d.Air.PressureKPa, d.Air.SurfaceK, type.Composition) && Civilizations.Arose(life, star, i, out _)) return true;
        return false;
    }

    private static BeltDraft Belt(PlanetaryRules r, string kind, double inner, double outer, ref ulong rng) =>
        new(kind, inner, outer, In(r.Fine.BeltInclinationDeg, ref rng), (int)CosmosMath.LogRange(ref rng, r.BeltMaxCount / 10.0, r.BeltMaxCount), SeedOf(ref rng));

    private static uint SeedOf(ref ulong rng) => (uint)(WorldRng.NextDouble(ref rng) * uint.MaxValue);

    private static double In(Span s, ref ulong rng) => CosmosMath.Range(ref rng, s.Min, s.Max);

    private static double LogIn(Span s, ref ulong rng) => CosmosMath.LogRange(ref rng, s.Min, s.Max);

    private static double Angle(ref ulong rng) => 360 * WorldRng.NextDouble(ref rng);

    private static Draft Planet(PlanetaryRules r, int index, Star star, double a, bool cold, ref ulong rng)
    {
        double u = WorldRng.NextDouble(ref rng);
        var kind = cold
            ? u < r.GasGiantChance ? BodyKind.GasGiant : u < r.GasGiantChance + r.IceGiantChance ? BodyKind.IceGiant
                : u < r.GasGiantChance + r.IceGiantChance + r.DwarfChance ? BodyKind.Dwarf : BodyKind.Rocky
            : u < r.HotGiantChance ? BodyKind.GasGiant : BodyKind.Rocky;
        double mass = kind switch // Terras
        {
            BodyKind.GasGiant => CosmosMath.LogRange(ref rng, r.GasMinEarths, r.GasMaxEarths),
            BodyKind.IceGiant => CosmosMath.LogRange(ref rng, r.IceMinEarths, r.IceMaxEarths),
            BodyKind.Dwarf => CosmosMath.LogRange(ref rng, r.DwarfMinEarths, r.DwarfMaxEarths),
            _ => CosmosMath.LogRange(ref rng, r.RockyMinEarths, r.RockyMaxEarths),
        };
        double radius = kind switch
        {
            BodyKind.GasGiant => r.GasRadiusEarths * CosmosMath.EarthRadiusKm * In(r.Fine.GasRadiusSpread, ref rng),
            BodyKind.IceGiant => r.IceRadiusEarths * CosmosMath.EarthRadiusKm * In(r.Fine.IceRadiusSpread, ref rng),
            BodyKind.Dwarf => IcyRadiusKm(r, mass * CosmosMath.EarthMassKg),
            _ => RockyRadiusKm(r, mass * CosmosMath.EarthMassKg),
        };
        double massKg = mass * CosmosMath.EarthMassKg;
        double wide = kind == BodyKind.Dwarf ? r.Fine.DwarfOrbitLooseness : 1;
        var orbit = new KeplerOrbit(a, r.MaxEccentricity * wide * Square(ref rng), r.MaxInclinationDeg * wide * WorldRng.NextDouble(ref rng),
            Angle(ref rng), Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, star.MassKg + massKg));
        bool locked = kind == BodyKind.Rocky && a < r.Fine.TidalLockAu * CosmosMath.AuKm * star.MassSolar; // maré forte prende a rotação à órbita
        long spin = locked ? orbit.PeriodMs : (long)(LogIn(r.Fine.SpinHours, ref rng) * WorldMillis.PerHour);
        double tilt = locked ? 0 : WorldRng.NextDouble(ref rng) < r.Fine.ToppledChance ? In(r.Fine.ToppledTiltDeg, ref rng) : In(r.Fine.TiltDeg, ref rng);
        var turning = new BodySpin(tilt, Angle(ref rng), 0, spin, Angle(ref rng));
        RingSystem? rings = kind is BodyKind.GasGiant or BodyKind.IceGiant && cold && WorldRng.NextDouble(ref rng) < r.RingChance
            ? new RingSystem(radius * In(r.Fine.RingInnerRadii, ref rng), radius * In(r.Fine.RingOuterRadii, ref rng),
                In(r.Fine.RingOpacity, ref rng), kind == BodyKind.GasGiant ? r.Fine.GasRingColor : r.Fine.IceRingColor, SeedOf(ref rng)) : null;
        double au = a / CosmosMath.AuKm;
        return new Draft(index, 0, kind, orbit, radius, massKg, turning, PickAtmosphere(r, kind, CelestialBody.EscapeOf(massKg, radius), star.LuminositySolar / (au * au), ref rng), rings, a);
    }

    private static double Square(ref ulong rng)
    {
        double u = WorldRng.NextDouble(ref rng);
        return u * u;
    }

    public static double RockyRadiusKm(PlanetaryRules r, double massKg) =>
        CosmosMath.EarthRadiusKm * CosmosMath.Pow(massKg / CosmosMath.EarthMassKg, r.RockyRadiusExponent);

    /// <summary>Massa de um corpo rochoso do raio dado (a relação massa–raio ao contrário; a Terra dá a Terra).</summary>
    public static double RockyMassKg(PlanetaryRules r, double radiusKm) =>
        CosmosMath.EarthMassKg * CosmosMath.Pow(radiusKm / CosmosMath.EarthRadiusKm, 1 / r.RockyRadiusExponent);

    private static double IcyRadiusKm(PlanetaryRules r, double massKg) =>
        CosmosMath.Pow(massKg / (2 * CosmosMath.TwoPi / 3 * r.IcyDensity), 1.0 / 3) / 1000;

    private static void Moons(PlanetaryRules r, Draft planet, Star star, List<Draft> bodies, ref ulong rng)
    {
        bool giant = planet.Kind is BodyKind.GasGiant or BodyKind.IceGiant;
        if (planet.Kind == BodyKind.Dwarf) return;
        int count = Math.Min(r.MaxMoons, CosmosMath.Poisson(ref rng, giant ? r.GiantMeanMoons : r.RockyMeanMoons));
        double hill = planet.Orbit.PeriapsisKm * CosmosMath.Pow(planet.MassKg / (3 * star.MassKg), 1.0 / 3) * r.HillShare;
        double a = planet.RadiusKm * In(r.Fine.FirstMoonRadii, ref rng);
        for (int i = 0; i < count && a < hill; i++, a *= In(r.Fine.MoonSpacing, ref rng))
        {
            double mass = planet.MassKg * CosmosMath.LogRange(ref rng, r.MoonMassRatioMin, giant ? r.MoonMassRatioMax : r.Fine.RockyMoonMassRatioMax);
            // a lua nasce no plano do equador do planeta
            var orbit = new KeplerOrbit(a, r.Fine.MoonMaxEccentricity * Square(ref rng), planet.Spin.TiltDeg, CosmosMath.Wrap((planet.Spin.AzimuthDeg + 90) / 360) * 360,
                Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, planet.MassKg + mass));
            double radius = IcyRadiusKm(r, mass);
            var turning = new BodySpin(planet.Spin.TiltDeg, planet.Spin.AzimuthDeg, 0, orbit.PeriodMs, Angle(ref rng));
            double au = planet.Orbit.SemiMajorAxisKm / CosmosMath.AuKm;
            var air = PickAtmosphere(r, BodyKind.Moon, CelestialBody.EscapeOf(mass, radius), star.LuminositySolar / (au * au), ref rng);
            bodies.Add(new Draft(planet.Planet, i + 1, BodyKind.Moon, orbit, radius, mass, turning, air, null, planet.PlanetAxisKm));
        }
    }

    private static void Comets(PlanetaryRules r, string systemId, Star star, List<CelestialBody> bodies, ref ulong rng)
    {
        int count = Math.Min(r.Fine.MaxComets, CosmosMath.Poisson(ref rng, r.MeanComets));
        double unit = Math.Sqrt(star.MassSolar) * CosmosMath.AuKm;
        for (int i = 0; i < count; i++)
        {
            double periapsis = Math.Max(4 * star.RadiusKm, LogIn(r.Fine.CometPeriapsisAu, ref rng) * unit), a = Math.Max(periapsis * 2, LogIn(r.Fine.CometAxisAu, ref rng) * unit);
            double radius = LogIn(r.Fine.CometRadiusKm, ref rng), mass = r.Fine.CometDensity * 2 * CosmosMath.TwoPi / 3 * radius * radius * radius * 1e9;
            bodies.Add(new CelestialBody($"{systemId}_c{i + 1}", null, BodyKind.Comet, null,
                new KeplerOrbit(a, 1 - periapsis / a, CosmosMath.Range(ref rng, 0, r.Fine.CometMaxInclinationDeg), Angle(ref rng), Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, star.MassKg)),
                radius, mass, new BodySpin(CosmosMath.Range(ref rng, 0, 180), Angle(ref rng), 0, (long)(In(r.Fine.CometSpinHours, ref rng) * WorldMillis.PerHour), 0),
                AbsoluteMagnitude: r.Fine.CometAbsoluteMagnitude - 5 * CosmosMath.Log10(radius)));
        }
    }

    /// <summary>A atmosfera que o corpo pode ter: dos tipos do dado, os da classe e da temperatura dele cujo gás a gravidade segura.</summary>
    private static AirDraft PickAtmosphere(PlanetaryRules r, BodyKind kind, double escape, double insolation, ref ulong rng)
    {
        double temp = Atmospheres.EquilibriumK(r, insolation), total = 0, pick = WorldRng.NextDouble(ref rng);
        for (int pass = 0; pass < 2; pass++)
        {
            double seen = 0;
            for (int i = 0; i < r.Atmospheres.Count; i++)
            {
                var type = r.Atmospheres[i];
                if (!type.Kinds.Contains(kind) || temp < type.MinTempK || temp >= type.MaxTempK || !Atmospheres.Holds(r, escape, temp, type.MolarMassG)) continue;
                seen += type.Weight;
                if (pass == 0 || pick * total >= seen) continue;
                double pressure = type.MaxPressureKPa > type.MinPressureKPa
                    ? CosmosMath.LogRange(ref rng, type.MinPressureKPa, type.MaxPressureKPa) : type.MinPressureKPa;
                double surface = temp + type.GreenhouseK * CosmosMath.Pow(pressure / 100, 1.0 / 3);
                return new AirDraft(type, pressure, surface);
            }
            total = seen;
        }
        return default;
    }
}
