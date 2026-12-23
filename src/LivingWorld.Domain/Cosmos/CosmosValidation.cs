namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: limites do bloco <c>Cosmos</c>. Nulo = válido; senão <c>campo: motivo</c>, com o caminho a partir do bloco.</summary>
public static partial class CosmosValidation
{
    public static string? Validate(CosmosRules c) =>
        UniverseIdError(c.UniverseId) ?? Galaxy(c.Galaxy) ?? Stars(c.Stars) ?? Planets(c.Planets) ?? Home(c.Home) ?? Life(c.Life)
        ?? Civilized("Home", c.Home, c.Life) ?? Systems(c) ?? Events(c.Events);

    private static string? UniverseIdError(string? id) => id is null || Slug(id) ? null : $"UniverseId: {SlugRule}";

    private const string SlugRule = "começa por letra minúscula e segue com letras minúsculas, números ou hífen (até 40)";

    private static bool Slug(string s) =>
        s.Length is > 0 and <= 40 && s[0] is >= 'a' and <= 'z' && s.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static string? In(string field, double value, double min, double max) =>
        value >= min && value <= max ? null : FormattableString.Invariant($"{field}: fora de [{min}, {max}]");

    private static string? Order(string field, double low, double high) => low <= high ? null : $"{field}: o mínimo passa do máximo";

    private static string? Galaxy(GalaxyRules g) =>
        In("Galaxy.RadiusLy", g.RadiusLy, 100, 1e6) ?? In("Galaxy.DiskScaleLy", g.DiskScaleLy, 10, 1e6)
        ?? In("Galaxy.DiskHeightLy", g.DiskHeightLy, 1, 1e6) ?? In("Galaxy.StarsPerCubicLy", g.StarsPerCubicLy, 0, 10)
        ?? In("Galaxy.ReferenceRadiusLy", g.ReferenceRadiusLy, 1, g.RadiusLy) ?? In("Galaxy.BulgeRadiusLy", g.BulgeRadiusLy, 0, g.RadiusLy)
        ?? In("Galaxy.BulgeStarsPerCubicLy", g.BulgeStarsPerCubicLy, 0, 1000) ?? In("Galaxy.Arms", g.Arms, 0, 12)
        ?? In("Galaxy.ArmPitchDeg", g.ArmPitchDeg, 1, 80) ?? In("Galaxy.ArmContrast", g.ArmContrast, 0, 1)
        ?? In("Galaxy.SectorLy", g.SectorLy, 1, 1000) ?? In("Galaxy.MaxStarsPerSector", g.MaxStarsPerSector, 1, 4000)
        ?? In("Galaxy.CentralBlackHoleSolarMasses", g.CentralBlackHoleSolarMasses, 0, 1e11)
        ?? In("Galaxy.MaxQueryRadius", g.MaxQueryRadius, 0, 5) ?? In("Galaxy.MaxStarsPerQuery", g.MaxStarsPerQuery, 1, 50_000);

    private static string? Law(string field, IReadOnlyList<MassPower> law, double fromMass)
    {
        if (law.Count == 0) return $"{field}: vazio";
        double last = fromMass;
        for (int i = 0; i < law.Count; i++)
        {
            if (!(law[i].UpToMass > last && law[i].UpToMass <= 1000)) return $"{field}[{i}].UpToMass: precisa crescer, até 1000";
            if (!(law[i].Factor > 0 && double.IsFinite(law[i].Factor))) return $"{field}[{i}].Factor: precisa ser positivo";
            if (!(Math.Abs(law[i].Exponent) <= 20)) return $"{field}[{i}].Exponent: fora de [-20, 20]";
            last = law[i].UpToMass;
        }
        return null;
    }

    private static string? Stars(StellarRules s)
    {
        if ((In("Stars.MinMass", s.MinMass, 0.01, 10) ?? Law("Stars.InitialMass", s.InitialMass, s.MinMass) ?? Law("Stars.Luminosity", s.Luminosity, 0)
            ?? Law("Stars.Radius", s.Radius, 0)) is { } law) return law;
        for (int i = 0; i < s.InitialMass.Count; i++) if (s.InitialMass[i].Exponent == 1) return $"Stars.InitialMass[{i}].Exponent: não pode ser 1";
        if (s.Classes.Count == 0) return "Stars.Classes: vazio";
        for (int i = 1; i < s.Classes.Count; i++) if (!(s.Classes[i].MinTempK < s.Classes[i - 1].MinTempK)) return $"Stars.Classes[{i}].MinTempK: precisa diminuir";
        if (s.Remnants.Count == 0) return "Stars.Remnants: vazio";
        for (int i = 0; i < s.Remnants.Count; i++)
        {
            var r = s.Remnants[i];
            if (i > 0 && !(r.UpToMass > s.Remnants[i - 1].UpToMass)) return $"Stars.Remnants[{i}].UpToMass: precisa crescer";
            if (r.Kind == StarKind.Star) return $"Stars.Remnants[{i}].Kind: precisa ser WhiteDwarf, Neutron ou BlackHole";
            if (!(r.Factor >= 0 && r.Offset >= 0 && r.Factor + r.Offset > 0)) return $"Stars.Remnants[{i}].Factor: massa final precisa ser positiva";
        }
        return In("Stars.SunLifetimeGyr", s.SunLifetimeGyr, 0.001, 1000) ?? In("Stars.OldestGyr", s.OldestGyr, 0.001, 1000)
            ?? In("Stars.GiantLifetimeShare", s.GiantLifetimeShare, 0, 1) ?? In("Stars.GiantMinBrightening", s.GiantMinBrightening, 1, 1e6)
            ?? In("Stars.GiantMaxBrightening", s.GiantMaxBrightening, s.GiantMinBrightening, 1e6) ?? In("Stars.GiantMassDamping", s.GiantMassDamping, 0, 10)
            ?? In("Stars.GiantMinTempK", s.GiantMinTempK, 1000, 50_000) ?? In("Stars.GiantMaxTempK", s.GiantMaxTempK, s.GiantMinTempK, 50_000)
            ?? In("Stars.WhiteDwarfRadius", s.WhiteDwarfRadius, 1e-4, 1) ?? In("Stars.WhiteDwarfTempK", s.WhiteDwarfTempK, 100, 1e6)
            ?? In("Stars.WhiteDwarfCooling", s.WhiteDwarfCooling, 0, 5) ?? In("Stars.NeutronRadiusKm", s.NeutronRadiusKm, 5, 100)
            ?? In("Stars.NeutronTempK", s.NeutronTempK, 1000, 1e9) ?? In("Stars.DiskChance", s.DiskChance, 0, 1)
            ?? In("Stars.MinAccretionPerYear", s.MinAccretionPerYear, 1e-20, 1) ?? In("Stars.MaxAccretionPerYear", s.MaxAccretionPerYear, s.MinAccretionPerYear, 1)
            ?? In("Stars.DiskOuterHorizons", s.DiskOuterHorizons, 4, 1e9);
    }

    private static string? Planets(PlanetaryRules p)
    {
        if ((In("Planets.MeanPlanets", p.MeanPlanets, 0, 30) ?? In("Planets.MaxPlanets", p.MaxPlanets, 0, 30)
            ?? In("Planets.FirstOrbitMinAu", p.FirstOrbitMinAu, 1e-3, 100) ?? In("Planets.FirstOrbitMaxAu", p.FirstOrbitMaxAu, p.FirstOrbitMinAu, 100)
            ?? In("Planets.SpacingMin", p.SpacingMin, 1.05, 10) ?? In("Planets.SpacingMax", p.SpacingMax, p.SpacingMin, 10)
            ?? In("Planets.SnowLineAu", p.SnowLineAu, 0, 1000) ?? In("Planets.HabitableInnerAu", p.HabitableInnerAu, 0, 1000)
            ?? In("Planets.HabitableOuterAu", p.HabitableOuterAu, p.HabitableInnerAu, 1000)
            ?? In("Planets.GasGiantChance", p.GasGiantChance, 0, 1) ?? In("Planets.IceGiantChance", p.IceGiantChance, 0, 1)
            ?? In("Planets.DwarfChance", p.DwarfChance, 0, 1) ?? In("Planets.HotGiantChance", p.HotGiantChance, 0, 1)
            ?? In("Planets.RockyMinEarths", p.RockyMinEarths, 1e-3, 20) ?? In("Planets.RockyMaxEarths", p.RockyMaxEarths, p.RockyMinEarths, 20)
            ?? In("Planets.GasMinEarths", p.GasMinEarths, 1, 5000) ?? In("Planets.GasMaxEarths", p.GasMaxEarths, p.GasMinEarths, 5000)
            ?? In("Planets.IceMinEarths", p.IceMinEarths, 1, 100) ?? In("Planets.IceMaxEarths", p.IceMaxEarths, p.IceMinEarths, 100)
            ?? In("Planets.DwarfMinEarths", p.DwarfMinEarths, 1e-6, 1) ?? In("Planets.DwarfMaxEarths", p.DwarfMaxEarths, p.DwarfMinEarths, 1)
            ?? In("Planets.RockyRadiusExponent", p.RockyRadiusExponent, 0.1, 1) ?? In("Planets.GasRadiusEarths", p.GasRadiusEarths, 1, 30)
            ?? In("Planets.IceRadiusEarths", p.IceRadiusEarths, 1, 30) ?? In("Planets.IcyDensity", p.IcyDensity, 100, 20_000)
            ?? In("Planets.MaxEccentricity", p.MaxEccentricity, 0, 0.45) ?? In("Planets.MaxInclinationDeg", p.MaxInclinationDeg, 0, 90)
            ?? In("Planets.Albedo", p.Albedo, 0, 0.99) ?? In("Planets.RockyMeanMoons", p.RockyMeanMoons, 0, 30)
            ?? In("Planets.GiantMeanMoons", p.GiantMeanMoons, 0, 30) ?? In("Planets.MaxMoons", p.MaxMoons, 0, 30)
            ?? In("Planets.MoonMassRatioMin", p.MoonMassRatioMin, 1e-12, 0.02) ?? In("Planets.MoonMassRatioMax", p.MoonMassRatioMax, p.MoonMassRatioMin, 0.1)
            ?? In("Planets.HillShare", p.HillShare, 0, 0.5) ?? In("Planets.RingChance", p.RingChance, 0, 1) ?? In("Planets.BeltChance", p.BeltChance, 0, 1)
            ?? In("Planets.BeltMaxCount", p.BeltMaxCount, 10, 100_000) ?? In("Planets.MeanComets", p.MeanComets, 0, 12)
            ?? In("Planets.RetentionFactor", p.RetentionFactor, 0.1, 1000) ?? Detail(p, p.Fine)) is { } error) return error;
        if (p.Layers.Count == 0) return "Planets.Layers: vazio";
        for (int i = 0; i < p.Layers.Count; i++)
            if (!(p.Layers[i].UpToScaleHeights > (i == 0 ? 0 : p.Layers[i - 1].UpToScaleHeights))) return $"Planets.Layers[{i}].UpToScaleHeights: precisa crescer";
        for (int i = 0; i < p.Atmospheres.Count; i++)
        {
            var a = p.Atmospheres[i];
            string at = $"Planets.Atmospheres[{i}]";
            if ((In($"{at}.Weight", a.Weight, 0, 1000) ?? In($"{at}.MolarMassG", a.MolarMassG, 1, 300) ?? In($"{at}.MinPressureKPa", a.MinPressureKPa, 1e-6, 1e8)
                ?? In($"{at}.MaxPressureKPa", a.MaxPressureKPa, a.MinPressureKPa, 1e8) ?? Order($"{at}.MinTempK", a.MinTempK, a.MaxTempK)
                ?? Air(at, a.Composition, a.Colors)) is { } bad) return bad;
        }
        return null;
    }

    private static string? Detail(PlanetaryRules p, PlanetaryDetail d) =>
        In("Planets.Detail.GasRadiusSpread", d.GasRadiusSpread, 0.1, 10) ?? In("Planets.Detail.IceRadiusSpread", d.IceRadiusSpread, 0.1, 10)
        ?? In("Planets.Detail.DwarfOrbitLooseness", d.DwarfOrbitLooseness, 0, 2) ?? In("Planets.Detail.SpinHours", d.SpinHours, 0.5, 1e5)
        ?? In("Planets.Detail.TidalLockAu", d.TidalLockAu, 0, 100) ?? In("Planets.Detail.TiltDeg", d.TiltDeg, 0, 180) ?? In("Planets.Detail.ToppledChance", d.ToppledChance, 0, 1)
        ?? In("Planets.Detail.ToppledTiltDeg", d.ToppledTiltDeg, 0, 180) ?? In("Planets.Detail.RockyMoonMassRatioMax", d.RockyMoonMassRatioMax, p.MoonMassRatioMin, 0.1)
        ?? In("Planets.Detail.FirstMoonRadii", d.FirstMoonRadii, 2.5, 1000) ?? In("Planets.Detail.MoonSpacing", d.MoonSpacing, 1.1, 10)
        ?? In("Planets.Detail.MoonMaxEccentricity", d.MoonMaxEccentricity, 0, 0.45) ?? In("Planets.Detail.RingInnerRadii", d.RingInnerRadii, 1, 100)
        ?? In("Planets.Detail.RingOuterRadii", d.RingOuterRadii, d.RingInnerRadii.Max, 100) ?? In("Planets.Detail.RingOpacity", d.RingOpacity, 0, 1)
        ?? (Color(d.GasRingColor) is { } gas ? $"Planets.Detail.GasRingColor: {gas}" : Color(d.IceRingColor) is { } ice ? $"Planets.Detail.IceRingColor: {ice}" : null)
        ?? In("Planets.Detail.AsteroidBeltShare.Min", d.AsteroidBeltShare.Min, 1, 10) ?? In("Planets.Detail.AsteroidBeltShare.Max", d.AsteroidBeltShare.Max, 0.01, 1)
        ?? In("Planets.Detail.IceBeltShare", d.IceBeltShare, 1, 1000) ?? In("Planets.Detail.BeltInclinationDeg", d.BeltInclinationDeg, 0, 90)
        ?? In("Planets.Detail.MaxComets", d.MaxComets, 0, 100) ?? In("Planets.Detail.CometPeriapsisAu", d.CometPeriapsisAu, 1e-3, 1000)
        ?? In("Planets.Detail.CometAxisAu", d.CometAxisAu, 1e-3, 1e5) ?? In("Planets.Detail.CometRadiusKm", d.CometRadiusKm, 0.01, 1000)
        ?? In("Planets.Detail.CometDensity", d.CometDensity, 10, 20_000) ?? In("Planets.Detail.CometMaxInclinationDeg", d.CometMaxInclinationDeg, 0, 180)
        ?? In("Planets.Detail.CometSpinHours", d.CometSpinHours, 0.1, 1e5) ?? In("Planets.Detail.CometAbsoluteMagnitude", d.CometAbsoluteMagnitude, -10, 30);

    private static string? In(string field, Span s, double min, double max) =>
        In($"{field}.Min", s.Min, min, max) ?? In($"{field}.Max", s.Max, min, max) ?? Order(field, s.Min, s.Max);

    private static string? Air(string at, IReadOnlyList<GasShare> gases, IReadOnlyList<string> colors)
    {
        if (gases.Count == 0 || gases.Any(g => !(g.Share is > 0 and <= 1)) || gases.Sum(g => g.Share) > 1.001) return $"{at}.Composition: frações em (0, 1] que somam até 1";
        if (colors.Count == 0) return $"{at}.Colors: vazio";
        for (int i = 0; i < colors.Count; i++) if (Color(colors[i]) is { } bad) return $"{at}.Colors[{i}]: {bad}";
        return null;
    }

    private static string? Color(string c) => c.Length == 7 && c[0] == '#' && c.Skip(1).All(char.IsAsciiHexDigit) ? null : "cor precisa ser #rrggbb";

    private static string? Atmosphere(string at, Atmosphere? a)
    {
        if (a is null) return null;
        if (a.Layers is null || a.Layers.Count == 0 || a.Composition is null || a.Colors is null) return $"{at}: faltam Layers, Composition ou Colors";
        for (int i = 0; i < a.Layers.Count; i++)
            if (!(a.Layers[i].ToKm > a.Layers[i].FromKm && a.Layers[i].FromKm >= (i == 0 ? 0 : a.Layers[i - 1].ToKm))) return $"{at}.Layers[{i}]: alturas precisam crescer";
        return In($"{at}.PressureKPa", a.PressureKPa, 0, 1e8) ?? In($"{at}.SurfaceTempK", a.SurfaceTempK, 1, 1e5)
            ?? In($"{at}.ScaleHeightKm", a.ScaleHeightKm, 0.1, 10_000) ?? Air(at, a.Composition, a.Colors);
    }

    private static string? Rings(string at, RingSystem? r, double radiusKm) => r is null ? null
        : In($"{at}.InnerKm", r.InnerKm, radiusKm, 1e9) ?? In($"{at}.OuterKm", r.OuterKm, r.InnerKm, 1e9) ?? In($"{at}.Opacity", r.Opacity, 0, 1)
            ?? (Color(r.Color ?? "") is { } bad ? $"{at}.Color: {bad}" : null);

    private static string? Home(HomeSystemRules h)
    {
        var w = h.World;
        if (h.Id != "home") return "Home.Id: o sistema do mundo é sempre 'home'";
        if (!Slug(w.Id)) return $"Home.World.Id: {SlugRule}";
        if (h.Star.Kind == StarKind.BlackHole && h.Star.AccretionPerYear <= 0) return "Home.Star.AccretionPerYear: sem disco, um buraco negro não ilumina o mundo";
        return (w.MassKg is { } mass ? In("Home.World.MassKg", mass, 1e20, 1e28) : null) ?? Atmosphere("Home.World.Atmosphere", w.Atmosphere)
            ?? In("Home.World.PressureKPa", w.PressureKPa, 0, 1e6) ?? In("Home.World.SurfaceTempK", w.SurfaceTempK, 1, 5000)
            ?? Rings("Home.World.Rings", w.Rings, 0)
            ?? In("Home.World.MoonMassKg", w.MoonMassKg, 1, 1e27) ?? In("Home.World.MoonRadiusKm", w.MoonRadiusKm, 0.1, 50_000)
            ?? In("Home.World.MoonEccentricity", w.MoonEccentricity, 0, 0.5) ?? In("Home.World.MoonInclinationDeg", w.MoonInclinationDeg, 0, 180)
            ?? In("Home.World.MoonNodeDeg", w.MoonNodeDeg, -360, 360) ?? In("Home.World.MoonPeriapsisDeg", w.MoonPeriapsisDeg, -360, 360)
            ?? In("Home.World.MoonNodePeriodDays", w.MoonNodePeriodDays, -1e9, 1e9) ?? In("Home.World.MoonApsisPeriodDays", w.MoonApsisPeriodDays, -1e9, 1e9)
            ?? Atmosphere("Home.World.MoonAtmosphere", w.MoonAtmosphere) ?? System("Home", h, w.Id);
    }

    private static string? Systems(CosmosRules c)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { "home", CosmosWorld.CoreId };
        for (int i = 0; i < c.Systems.Count; i++)
        {
            string at = $"Systems[{i}]";
            if (!Slug(c.Systems[i].Id)) return $"{at}.Id: {SlugRule}";
            if (!ids.Add(c.Systems[i].Id)) return $"{at}.Id: '{c.Systems[i].Id}' já existe";
            if ((System(at, c.Systems[i], null) ?? Civilized(at, c.Systems[i], c.Life)) is { } bad) return bad;
        }
        return null;
    }

    private static string? System(string at, DeclaredSystem s, string? worldId)
    {
        if (s.PositionLy.Count != 3 || s.PositionLy.Any(v => !(Math.Abs(v) <= 1e7))) return $"{at}.PositionLy: três números (x, y, z) em anos-luz";
        var star = s.Star;
        if ((In($"{at}.Star.MassSolar", star.MassSolar, 0.01, star.Kind == StarKind.BlackHole ? 1e11 : 1000)
            ?? (star.RadiusSolar is { } r ? In($"{at}.Star.RadiusSolar", r, 1e-6, 10_000) : null) ?? (star.TempK is { } t ? In($"{at}.Star.TempK", t, 100, 1e8) : null)
            ?? In($"{at}.Star.AgeGyr", star.AgeGyr, 0, 1000) ?? In($"{at}.Star.AccretionPerYear", star.AccretionPerYear, 0, 1)) is { } bad) return bad;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (worldId is not null) ids.Add(worldId);
        for (int i = 0; i < (s.Bodies?.Count ?? 0); i++)
            if (Body($"{at}.Bodies[{i}]", s.Bodies![i], ids) is { } error) return error;
        for (int i = 0; i < s.Belts.Count; i++)
        {
            var b = s.Belts[i];
            string here = $"{at}.Belts[{i}]";
            if (!Slug(b.Id) || !ids.Add(b.Id)) return $"{here}.Id: repetido ou inválido; {SlugRule}";
            if ((In($"{here}.InnerKm", b.InnerKm, 1, 1e13) ?? In($"{here}.OuterKm", b.OuterKm, b.InnerKm, 1e13)
                ?? In($"{here}.InclinationDeg", b.InclinationDeg, 0, 90) ?? In($"{here}.Count", b.Count, 0, 100_000)) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Body(string at, BodySpec b, HashSet<string> known)
    {
        if (!Slug(b.Id)) return $"{at}.Id: {SlugRule}";
        if (b.Parent is { } parent && !known.Contains(parent)) return $"{at}.Parent: '{parent}' não foi declarado antes";
        if (!known.Add(b.Id)) return $"{at}.Id: '{b.Id}' já existe no sistema";
        return In($"{at}.RadiusKm", b.RadiusKm, 0.001, 1e6) ?? In($"{at}.SemiMajorAxisKm", b.SemiMajorAxisKm, b.RadiusKm, 1e13) ?? In($"{at}.Eccentricity", b.Eccentricity, 0, 0.9999)
            ?? In($"{at}.InclinationDeg", b.InclinationDeg, 0, 180) ?? In($"{at}.NodeDeg", b.NodeDeg, -360, 360) ?? In($"{at}.PeriapsisDeg", b.PeriapsisDeg, -360, 360)
            ?? In($"{at}.MeanAnomalyDeg", b.MeanAnomalyDeg, -360, 360) ?? In($"{at}.MassKg", b.MassKg, 1, 1e30)
            ?? In($"{at}.RotationHours", b.RotationHours, -1e6, 1e6) ?? In($"{at}.AxialTiltDeg", b.AxialTiltDeg, 0, 180) ?? In($"{at}.AxisAzimuthDeg", b.AxisAzimuthDeg, -360, 360)
            ?? (b.AbsoluteMagnitude is { } m ? In($"{at}.AbsoluteMagnitude", m, -10, 40) : null)
            ?? Atmosphere($"{at}.Atmosphere", b.Atmosphere) ?? Rings($"{at}.Rings", b.Rings, b.RadiusKm);
    }
}
