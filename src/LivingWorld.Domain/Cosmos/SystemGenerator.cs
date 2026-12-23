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
        double massRoot = Math.Sqrt(star.MassSolar), light = Math.Sqrt(Math.Max(star.LuminositySolar, 1e-6));
        // gigante, anã branca e resto de supernova: o que orbitava mais perto que a estrela inchada não sobrou
        double innermost = Math.Max(3 * star.RadiusKm, star.Kind == StarKind.Star ? 0 : 2 * CosmosMath.AuKm);
        double a = CosmosMath.LogRange(ref rng, r.FirstOrbitMinAu, r.FirstOrbitMaxAu) * massRoot * CosmosMath.AuKm;
        int count = Math.Min(r.MaxPlanets, CosmosMath.Poisson(ref rng, r.MeanPlanets));
        double previous = 0;
        for (int i = 0; i < count; i++, previous = a, a *= CosmosMath.Range(ref rng, r.SpacingMin, r.SpacingMax))
        {
            ulong own = CosmosMath.Mix(seed, 100 + i);
            if (a < innermost || (keepClearKm > 0 && a > keepClearKm / r.SpacingMin && a < keepClearKm * r.SpacingMin)) continue;
            var planet = Planet(r, $"{systemId}_{i + 1}", star, a, a > r.SnowLineAu * light * CosmosMath.AuKm, ref own);
            // antes de um gigante, a faixa em que nada se junta: o cinturão de asteroides
            if (planet.Kind == BodyKind.GasGiant && previous > innermost && belts.Count == 0 && WorldRng.NextDouble(ref own) < r.BeltChance)
                belts.Add(Belt(r, $"{systemId}_belt{belts.Count + 1}", "asteroid", previous * 1.1, a * 0.65, ref own));
            bodies.Add(planet);
            Moons(r, planet, star, bodies, ref own);
        }
        if (bodies.Count > 0 && WorldRng.NextDouble(ref rng) < r.BeltChance)
            belts.Add(Belt(r, $"{systemId}_belt{belts.Count + 1}", "ice", Math.Max(previous, 1) * 1.2, Math.Max(previous, 1) * 2, ref rng));
        Comets(r, systemId, star, bodies, ref rng);
        belts.RemoveAll(b => b.InnerKm >= b.OuterKm);
        return (bodies, belts);
    }

    private static AsteroidBelt Belt(PlanetaryRules r, string id, string kind, double inner, double outer, ref ulong rng) =>
        new(id, kind, inner, outer, CosmosMath.Range(ref rng, 3, 15), (int)CosmosMath.LogRange(ref rng, r.BeltMaxCount / 10.0, r.BeltMaxCount),
            SeedOf(ref rng));

    private static uint SeedOf(ref ulong rng) => (uint)(WorldRng.NextDouble(ref rng) * uint.MaxValue);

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
            BodyKind.GasGiant => r.GasRadiusEarths * CosmosMath.EarthRadiusKm * CosmosMath.Range(ref rng, 0.85, 1.15),
            BodyKind.IceGiant => r.IceRadiusEarths * CosmosMath.EarthRadiusKm * CosmosMath.Range(ref rng, 0.9, 1.1),
            BodyKind.Dwarf => IcyRadiusKm(r, mass * CosmosMath.EarthMassKg),
            _ => RockyRadiusKm(r, mass * CosmosMath.EarthMassKg),
        };
        double massKg = mass * CosmosMath.EarthMassKg;
        double wide = kind == BodyKind.Dwarf ? 2 : 1; // anão: órbita mais solta
        var orbit = new KeplerOrbit(a, r.MaxEccentricity * wide * Square(ref rng), r.MaxInclinationDeg * wide * WorldRng.NextDouble(ref rng),
            Angle(ref rng), Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, star.MassKg + massKg));
        bool locked = kind == BodyKind.Rocky && a < 0.25 * CosmosMath.AuKm * star.MassSolar; // maré forte prende a rotação à órbita
        long spin = locked ? orbit.PeriodMs : (long)(CosmosMath.LogRange(ref rng, 8, 60) * WorldMillis.PerHour);
        double tilt = locked ? 0 : WorldRng.NextDouble(ref rng) < 0.1 ? CosmosMath.Range(ref rng, 45, 178) : CosmosMath.Range(ref rng, 0, 35);
        var body = new CelestialBody(id, null, kind, null, orbit, radius, massKg, new BodySpin(tilt, Angle(ref rng), 0, spin, Angle(ref rng)));
        RingSystem? rings = kind is BodyKind.GasGiant or BodyKind.IceGiant && cold && WorldRng.NextDouble(ref rng) < r.RingChance
            ? new RingSystem(radius * CosmosMath.Range(ref rng, 1.2, 1.5), radius * CosmosMath.Range(ref rng, 1.8, 2.4), // dentro do limite de Roche (~2,4 raios)
                CosmosMath.Range(ref rng, 0.1, 0.9), kind == BodyKind.GasGiant ? "#d8c7a3" : "#9aa7b0", SeedOf(ref rng)) : null;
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
        double a = planet.RadiusKm * CosmosMath.Range(ref rng, 4, 9);
        for (int i = 0; i < count && a < hill; i++, a *= CosmosMath.Range(ref rng, 1.45, 2.1))
        {
            double mass = planet.MassKg * CosmosMath.LogRange(ref rng, r.MoonMassRatioMin, giant ? r.MoonMassRatioMax : 0.02);
            // a lua nasce no plano do equador do planeta
            var orbit = new KeplerOrbit(a, 0.03 * Square(ref rng), planet.Spin.TiltDeg, CosmosMath.Wrap((planet.Spin.AzimuthDeg + 90) / 360) * 360,
                Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, planet.MassKg + mass));
            var moon = new CelestialBody($"{planet.Id}_{i + 1}", planet.Id, BodyKind.Moon, null, orbit, IcyRadiusKm(r, mass), mass,
                new BodySpin(planet.Spin.TiltDeg, planet.Spin.AzimuthDeg, 0, orbit.PeriodMs, Angle(ref rng)));
            double au = planet.Orbit.SemiMajorAxisKm / CosmosMath.AuKm;
            bodies.Add(moon with { Atmosphere = PickAtmosphere(r, moon, star.LuminositySolar / (au * au), ref rng) });
        }
    }

    private static void Comets(PlanetaryRules r, string systemId, Star star, List<CelestialBody> bodies, ref ulong rng)
    {
        int count = Math.Min(12, CosmosMath.Poisson(ref rng, r.MeanComets));
        double unit = Math.Sqrt(star.MassSolar) * CosmosMath.AuKm;
        for (int i = 0; i < count; i++)
        {
            double periapsis = Math.Max(4 * star.RadiusKm, CosmosMath.LogRange(ref rng, 0.2, 3) * unit), a = Math.Max(periapsis * 2, CosmosMath.LogRange(ref rng, 3, 60) * unit);
            double radius = CosmosMath.LogRange(ref rng, 0.5, 12), mass = 600 * 2 * CosmosMath.TwoPi / 3 * radius * radius * radius * 1e9;
            bodies.Add(new CelestialBody($"{systemId}_c{i + 1}", null, BodyKind.Comet, null,
                new KeplerOrbit(a, 1 - periapsis / a, CosmosMath.Range(ref rng, 0, 175), Angle(ref rng), Angle(ref rng), Angle(ref rng), KeplerOrbit.PeriodOf(a, star.MassKg)),
                radius, mass, new BodySpin(CosmosMath.Range(ref rng, 0, 180), Angle(ref rng), 0, (long)(CosmosMath.Range(ref rng, 5, 60) * WorldMillis.PerHour), 0),
                AbsoluteMagnitude: 9 - 5 * CosmosMath.Log10(radius))); // Halley: 5,5 km → ~5,3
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
