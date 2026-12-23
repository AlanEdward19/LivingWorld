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
        var bodies = new List<CelestialBody>();
        var belts = new List<AsteroidBelt>();
        ulong rng = CosmosMath.Mix(seed, 0x9A);
        double light = Math.Sqrt(Math.Max(star.LuminositySolar, 1e-6)), innermost = Innermost(star);
        double a = FirstOrbit(r, star, ref rng), previous = 0;
        int count = Math.Min(r.MaxPlanets, CosmosMath.Poisson(ref rng, r.MeanPlanets));
        for (int i = 0; i < count; i++, previous = a, a *= CosmosMath.Range(ref rng, r.SpacingMin, r.SpacingMax))
        {
            ulong own = CosmosMath.Mix(seed, 100 + i);
            if (a < innermost || (keepClearKm > 0 && a > keepClearKm / r.SpacingMin && a < keepClearKm * r.SpacingMin)) continue;
            var planet = Planet(r, $"{systemId}_{i + 1}", star, a, a > r.SnowLineAu * light * CosmosMath.AuKm, ref own);
            // antes de um gigante, a faixa em que nada se junta: o cinturão de asteroides
            if (planet.Kind == BodyKind.GasGiant && previous > innermost && belts.Count == 0 && WorldRng.NextDouble(ref own) < r.BeltChance)
                belts.Add(Belt(r, $"{systemId}_belt{belts.Count + 1}", "asteroid", previous * r.Fine.AsteroidBeltShare.Min, a * r.Fine.AsteroidBeltShare.Max, ref own));
            bodies.Add(planet);
            Moons(r, planet, star, bodies, ref own);
        }
        if (bodies.Count > 0 && WorldRng.NextDouble(ref rng) < r.BeltChance)
            belts.Add(Belt(r, $"{systemId}_belt{belts.Count + 1}", "ice", Math.Max(previous, 1) * r.Fine.IceBeltShare.Min, Math.Max(previous, 1) * r.Fine.IceBeltShare.Max, ref rng));
        Comets(r, systemId, star, bodies, ref rng);
        belts.RemoveAll(b => b.InnerKm >= b.OuterKm);
        return (bodies, belts);
    }

    /// <summary>Gigante, anã branca e resto de supernova: o que orbitava mais perto que a estrela inchada não sobrou.</summary>
    private static double Innermost(Star star) => Math.Max(3 * star.RadiusKm, star.Kind == StarKind.Star ? 0 : 2 * CosmosMath.AuKm);

    private static double FirstOrbit(PlanetaryRules r, Star star, ref ulong rng) =>
        CosmosMath.LogRange(ref rng, r.FirstOrbitMinAu, r.FirstOrbitMaxAu) * Math.Sqrt(star.MassSolar) * CosmosMath.AuKm;

    /// <summary>#697: falso = nenhum corpo desta estrela serve à vida, sem montar o sistema: só o planeta da zona habitável e as luas dele são
    /// gerados, com os mesmos sorteios de <see cref="Generate"/>. Verdadeiro = pode servir; quem decide é o sistema montado.</summary>
    public static bool MayHostLife(PlanetaryRules r, LifeRules life, Star star, double diskOuterHorizons)
    {
        ulong rng = CosmosMath.Mix(star.Seed, 0x9A);
        double light = Math.Sqrt(Math.Max(star.LuminositySolar, 1e-6)), innermost = Innermost(star), a = FirstOrbit(r, star, ref rng);
        int count = Math.Min(r.MaxPlanets, CosmosMath.Poisson(ref rng, r.MeanPlanets));
        PlanetarySystem? near = null;
        for (int i = 0; i < count; i++, a *= CosmosMath.Range(ref rng, r.SpacingMin, r.SpacingMax))
        {
            if (a < innermost) continue;
            near ??= new PlanetarySystem("", null, star, new List<CelestialBody>(), [], r, diskOuterHorizons);
            if (a < near.HabitableInnerKm) continue;
            if (a > near.HabitableOuterKm) return false;
            ulong own = CosmosMath.Mix(star.Seed, 100 + i);
            var planet = Planet(r, "p", star, a, a > r.SnowLineAu * light * CosmosMath.AuKm, ref own);
            if (planet.Kind == BodyKind.GasGiant) return true; // o cinturão dele sorteia antes das luas: só o sistema inteiro sabe
            var bodies = new List<CelestialBody> { planet };
            Moons(r, planet, star, bodies, ref own);
            var here = near with { Bodies = bodies };
            foreach (var body in bodies) if (Civilizations.Habitable(life, here, body)) return true;
        }
        return false;
    }

    private static AsteroidBelt Belt(PlanetaryRules r, string id, string kind, double inner, double outer, ref ulong rng) =>
        new(id, kind, inner, outer, In(r.Fine.BeltInclinationDeg, ref rng), (int)CosmosMath.LogRange(ref rng, r.BeltMaxCount / 10.0, r.BeltMaxCount),
            SeedOf(ref rng));

    private static uint SeedOf(ref ulong rng) => (uint)(WorldRng.NextDouble(ref rng) * uint.MaxValue);

    private static double In(Span s, ref ulong rng) => CosmosMath.Range(ref rng, s.Min, s.Max);

    private static double LogIn(Span s, ref ulong rng) => CosmosMath.LogRange(ref rng, s.Min, s.Max);

    private static double Angle(ref ulong rng) => 360 * WorldRng.NextDouble(ref rng);

    private static CelestialBody Planet(PlanetaryRules r, string id, Star star, double a, bool cold, ref ulong rng)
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
        var body = new CelestialBody(id, null, kind, null, orbit, radius, massKg, new BodySpin(tilt, Angle(ref rng), 0, spin, Angle(ref rng)));
        RingSystem? rings = kind is BodyKind.GasGiant or BodyKind.IceGiant && cold && WorldRng.NextDouble(ref rng) < r.RingChance
            ? new RingSystem(radius * In(r.Fine.RingInnerRadii, ref rng), radius * In(r.Fine.RingOuterRadii, ref rng),
                In(r.Fine.RingOpacity, ref rng), kind == BodyKind.GasGiant ? r.Fine.GasRingColor : r.Fine.IceRingColor, SeedOf(ref rng)) : null;
        double au = a / CosmosMath.AuKm;
        return body with { Rings = rings, Atmosphere = PickAtmosphere(r, body, star.LuminositySolar / (au * au), ref rng) };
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

    private static void Moons(PlanetaryRules r, CelestialBody planet, Star star, List<CelestialBody> bodies, ref ulong rng)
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
            var moon = new CelestialBody($"{planet.Id}_{i + 1}", planet.Id, BodyKind.Moon, null, orbit, IcyRadiusKm(r, mass), mass,
                new BodySpin(planet.Spin.TiltDeg, planet.Spin.AzimuthDeg, 0, orbit.PeriodMs, Angle(ref rng)));
            double au = planet.Orbit.SemiMajorAxisKm / CosmosMath.AuKm;
            bodies.Add(moon with { Atmosphere = PickAtmosphere(r, moon, star.LuminositySolar / (au * au), ref rng) });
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
    private static Atmosphere? PickAtmosphere(PlanetaryRules r, CelestialBody body, double insolation, ref ulong rng)
    {
        double temp = Atmospheres.EquilibriumK(r, insolation), escape = body.EscapeKmS, total = 0, pick = WorldRng.NextDouble(ref rng);
        for (int pass = 0; pass < 2; pass++)
        {
            double seen = 0;
            foreach (var type in r.Atmospheres)
            {
                if (!type.Kinds.Contains(body.Kind) || temp < type.MinTempK || temp >= type.MaxTempK || !Atmospheres.Holds(r, escape, temp, type.MolarMassG)) continue;
                seen += type.Weight;
                if (pass == 0 || pick * total >= seen) continue;
                double pressure = type.MaxPressureKPa > type.MinPressureKPa
                    ? CosmosMath.LogRange(ref rng, type.MinPressureKPa, type.MaxPressureKPa) : type.MinPressureKPa;
                double surface = temp + type.GreenhouseK * CosmosMath.Pow(pressure / 100, 1.0 / 3);
                return Atmospheres.Build(r, pressure, surface, type.MolarMassG, body.GravityMs2, type.Composition, type.Colors);
            }
            total = seen;
        }
        return null;
    }
}
