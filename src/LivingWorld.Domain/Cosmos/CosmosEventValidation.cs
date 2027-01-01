using LivingWorld.Domain.Invention;

namespace LivingWorld.Domain.Cosmos;

// Parte de CosmosValidation — eventos, vida e viagens.
public static partial class CosmosValidation
{
    private static string? Events(CosmosEventRules e) =>
        In("Events.MaxWindowDays", e.MaxWindowDays, 1, 100_000) ?? In("Events.NakedEyeMagnitude", e.NakedEyeMagnitude, -30, 15)
        ?? Showers(e.Showers) ?? Impacts(e.Impacts) ?? Storms(e.Storms)
        ?? In("Events.Supernovae.PerCentury", e.Supernovae.PerCentury, 0, 1000) ?? In("Events.Supernovae.AbsoluteMagnitude", e.Supernovae.AbsoluteMagnitude, -25, 0)
        ?? In("Events.Supernovae.ExtinctionPer1000Ly", e.Supernovae.ExtinctionPer1000Ly, 0, 100) ?? In("Events.Supernovae.FadePerDay", e.Supernovae.FadePerDay, 1e-4, 10)
        ?? Radiation(e.Supernovae.Radiation ?? NovaRadiation.Usual)
        ?? Ends(e.Ends) ?? Flight(e.Flight) ?? Falls(e.Falling) ?? Omens(e.Omens) ?? Voyages(e.Voyages);

    private static string? Ids<T>(string at, IReadOnlyList<T> items, Func<T, string> id)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < items.Count; i++)
        {
            if (!Slug(id(items[i]))) return $"{at}[{i}].Id: {SlugRule}";
            if (!seen.Add(id(items[i]))) return $"{at}[{i}].Id: '{id(items[i])}' já existe";
        }
        return null;
    }

    private static string? Showers(MeteorShowerRules s)
    {
        const string At = "Events.Showers";
        if ((In($"{At}.MaxOrbitDistanceAu", s.MaxOrbitDistanceAu, 0, 1) ?? In($"{At}.RateAtContact", s.RateAtContact, 0, 1e6)
            ?? In($"{At}.RateFalloffAu", s.RateFalloffAu, 1e-4, 10) ?? In($"{At}.HalfWidthDays", s.HalfWidthDays, 0.01, 60)
            ?? Ids($"{At}.Declared", s.Declared, d => d.Id)) is { } bad) return bad;
        for (int i = 0; i < s.Declared.Count; i++)
        {
            var d = s.Declared[i];
            string at = $"{At}.Declared[{i}]";
            if ((In($"{at}.SolarLongitudeDeg", d.SolarLongitudeDeg, 0, 360) ?? In($"{at}.RadiantLonDeg", d.RadiantLonDeg, -360, 360)
                ?? In($"{at}.RadiantLatDeg", d.RadiantLatDeg, -90, 90) ?? In($"{at}.Rate", d.Rate, 0, 1e6) ?? In($"{at}.HalfWidthDays", d.HalfWidthDays, 0.01, 60)) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Curve(string at, IReadOnlyList<CurvePoint> points, double max)
    {
        if (points.Count == 0) return $"{at}: vazio";
        for (int i = 0; i < points.Count; i++)
        {
            if (!(points[i].At > (i == 0 ? 0 : points[i - 1].At) && double.IsFinite(points[i].At))) return $"{at}[{i}].At: precisa ser positivo e crescer";
            if (In($"{at}[{i}].Value", points[i].Value, 0, max) is { } bad) return bad;
        }
        return null;
    }

    private static string? Impacts(ImpactRules r)
    {
        const string At = "Events.Impacts";
        var e = r.Effects;
        if ((In($"{At}.PerYearAbove1Kt", r.PerYearAbove1Kt, 0, 1e4) ?? In($"{At}.Exponent", r.Exponent, 0.1, 5) ?? In($"{At}.MinEnergyMt", r.MinEnergyMt, 1e-3, 1e9)
            ?? In($"{At}.MaxEnergyMt", r.MaxEnergyMt, r.MinEnergyMt, 1e12) ?? In($"{At}.VelocityKmS", r.VelocityKmS, 1, 100) ?? In($"{At}.DensityKgM3", r.DensityKgM3, 100, 20_000)
            ?? In($"{At}.AirburstBelowM", r.AirburstBelowM, 0, 1000)
            ?? Curve($"{At}.Effects.DeathsByPressure", e.DeathsByPressure, 1) ?? Curve($"{At}.Effects.HousesByPressure", e.HousesByPressure, 1)
            ?? Curve($"{At}.Effects.DeathsByHeat", e.DeathsByHeat, 1) ?? Curve($"{At}.Effects.FiresByHeat", e.FiresByHeat, 1)
            ?? Curve($"{At}.Effects.CoolingByEnergy", e.CoolingByEnergy, 60) ?? In($"{At}.Effects.DustOnsetDays", e.DustOnsetDays, 0.1, 1000)
            ?? In($"{At}.Effects.DustDecayDays", e.DustDecayDays, 1, 100_000) ?? In($"{At}.Effects.LuminousShare", e.LuminousShare, 0, 1)
            ?? In($"{At}.Effects.HarvestLossPerC", e.HarvestLossPerC ?? 0, 0, 1)
            ?? Ids($"{At}.Declared", r.Declared, d => d.Id)) is { } bad) return bad;
        for (int i = 0; i < r.Declared.Count; i++)
        {
            var d = r.Declared[i];
            string at = $"{At}.Declared[{i}]";
            if ((In($"{at}.AtDay", d.AtDay, 0, 1e8) ?? In($"{at}.Lat", d.Lat, -90, 90) ?? In($"{at}.Lon", d.Lon, -180, 180) ?? In($"{at}.DiameterM", d.DiameterM, 1, 1e6)
                ?? In($"{at}.VelocityKmS", d.VelocityKmS ?? 1, 1, 200) ?? In($"{at}.DensityKgM3", d.DensityKgM3 ?? 1000, 100, 20_000)
                ?? In($"{at}.WarningDays", d.WarningDays, 0, 1e6)) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Radiation(NovaRadiation r) =>
        In("Events.Supernovae.Radiation.OzoneLoss", r.OzoneLoss, 0, 1) ?? In("Events.Supernovae.Radiation.AtLy", r.AtLy, 0.1, 10_000)
        ?? In("Events.Supernovae.Radiation.RecoveryDays", r.RecoveryDays, 1, 1e6) ?? In("Events.Supernovae.Radiation.DeathsPerYear", r.DeathsPerYear, 0, 1)
        ?? In("Events.Supernovae.Radiation.HarvestLoss", r.HarvestLoss, 0, 1);

    private static string? Storms(SolarStormRules s) =>
        In("Events.Storms.PerYear", s.PerYear, 0, 1000) ?? In("Events.Storms.ReferenceNt", s.ReferenceNt, 1, 1e4) ?? In("Events.Storms.Exponent", s.Exponent, 0.1, 10)
        ?? In("Events.Storms.MinNt", s.MinNt, 50, 1e4) ?? In("Events.Storms.MaxNt", s.MaxNt, s.MinNt, 1e5) ?? In("Events.Storms.AuroraLatDeg", s.AuroraLatDeg, 0, 90)
        ?? In("Events.Storms.AuroraDegPerNt", s.AuroraDegPerNt, 0, 1) ?? In("Events.Storms.MeanHours", s.MeanHours, 1, 1000)
        ?? In("Events.Storms.BlackoutNt", s.BlackoutNt, 1, 1e5) ?? In("Events.Storms.BlackoutHours", s.BlackoutHours, 0, 10_000)
        ?? In("Events.Storms.BlackoutMinLatDeg", s.BlackoutMinLatDeg, 0, 90);

    private static string? Omens(OmenRules o) =>
        Feeling("Events.Omens.Sign", o.Sign) ?? Feeling("Events.Omens.Struck", o.Struck) ?? In("Events.Omens.SolarEclipse", o.SolarEclipse, 0, 2)
        ?? In("Events.Omens.LunarEclipse", o.LunarEclipse, 0, 2) ?? In("Events.Omens.Comet", o.Comet, 0, 2) ?? In("Events.Omens.Aurora", o.Aurora, 0, 2)
        ?? In("Events.Omens.Supernova", o.Supernova, 0, 2) ?? In("Events.Omens.Approaching", o.Approaching, 0, 2)
        ?? In("Events.Omens.MinSunCovered", o.MinSunCovered, 0, 1) ?? In("Events.Omens.BrightMagnitude", o.BrightMagnitude, -30, 6)
        ?? In("Events.Omens.KnowledgeCalm", o.KnowledgeCalm, 0, 1);

    private static string? Feeling(string at, Cognition.LifeEventImpact i) =>
        In($"{at}.Salience", i.Salience, 0, 100) ?? In($"{at}.Grief", i.Grief, 0, 1) ?? In($"{at}.Fear", i.Fear, 0, 1) ?? In($"{at}.Anger", i.Anger, 0, 1)
        ?? In($"{at}.Joy", i.Joy, 0, 1) ?? In($"{at}.Shame", i.Shame, 0, 1);

    private static string? Ends(WorldEndRules e)
    {
        const string At = "Events.Ends";
        if ((In($"{At}.PerCentury", e.PerCentury, 0, 100) ?? In($"{At}.WithinLy", e.WithinLy, 1, 1e5) ?? In($"{At}.MinWarningDays", e.MinWarningDays, 1, 1e6)
            ?? In($"{At}.MaxWarningDays", e.MaxWarningDays, e.MinWarningDays, 1e6) ?? In($"{At}.SterilizingJPerM2", e.SterilizingJPerM2, 1, 1e20)
            ?? Ids($"{At}.Declared", e.Declared, d => d.Id)) is { } bad) return bad;
        for (int i = 0; i < e.Declared.Count; i++)
        {
            var d = e.Declared[i];
            string at = $"{At}.Declared[{i}]";
            if (!Enum.IsDefined(d.Cause)) return $"{at}.Cause: desconhecida";
            // antes do primeiro dia vale: quem fugiu já pode estar a caminho (#1369)
            if ((In($"{at}.AtDay", d.AtDay, -1e8, 1e8) ?? In($"{at}.Sends", d.Sends ?? 0, 0, 100) ?? In($"{at}.WarningDays", d.WarningDays, 0.01, 1e6) ?? In($"{at}.ImpactorMassKg", d.ImpactorMassKg, 0, 1e28)
                ?? In($"{at}.ImpactorVelocityKmS", d.ImpactorVelocityKmS, 1, 200)) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Flight(ExodusRules x) =>
        In("Events.Exodus.PerEnd", x.PerEnd, 0, 100) ?? In("Events.Exodus.AgeYears", x.AgeYears, 0, 100) ?? In("Events.Exodus.AgingAboard", x.AgingAboard, 0, 1)
        ?? In("Events.Exodus.AimErrorKm", x.AimErrorKm, 0, 1000) ?? In("Events.Exodus.CapsuleLifeHours", x.CapsuleLifeHours, 1, 1e9)
        ?? (x.Capsule?.Any(p => !Enum.IsDefined(p.Shape) || p.LengthMm < 1 || p.WidthMm < 1 || p.HeightMm < 1 || p.WallMm < 0) == true ? "Events.Exodus.Capsule: forma ou medida inválida" : null)
        ?? (x.Capsule is { Count: 0 or > Design.MaxParts } ? $"Events.Exodus.Capsule: de 1 a {Design.MaxParts} peças" : null) ?? In("Events.Exodus.RescueBond", x.RescueBond, 0, 100)
        ?? In("Events.Exodus.MuscleByGravity", x.MuscleByGravity, 0, 1) ?? In("Events.Exodus.HeightByGravity", x.HeightByGravity, -0.5, 0)
        ?? In("Events.Exodus.Interfertility", x.Interfertility, 0, 1) ?? (x.Craft is { } craft ? Craft(craft) : null);

    private static string? Craft(CraftRules c)
    {
        const string At = "Events.Exodus.Craft";
        if ((In($"{At}.ExhaustVelocityC", c.ExhaustVelocityC, 0.1, 1) ?? In($"{At}.FuelMargin", c.FuelMargin, 0, 100) ?? In($"{At}.SupportMargin", c.SupportMargin, 0, 1000)
            ?? In($"{At}.BuildDays", c.BuildDays, 1e-3, 1e6) ?? In($"{At}.RadiationSvPerYear", c.RadiationSvPerYear, 0, 1000) ?? In($"{At}.Shielding", c.Shielding, 0, 1)
            ?? In($"{At}.HealthPerSv", c.HealthPerSv, 0, 10) ?? In($"{At}.StretchLy", c.StretchLy, 0.01, 1e5) ?? In($"{At}.FoundPerYear", c.FoundPerYear, 0, 1000)
            ?? In($"{At}.DriftYears", c.DriftYears, 0, 200) ?? Ids($"{At}.Hazards", c.Hazards, h => h.Id)) is { } bad) return bad;
        for (int i = 0; i < c.Hazards.Count; i++)
        {
            var h = c.Hazards[i];
            string at = $"{At}.Hazards[{i}]";
            if ((In($"{at}.PerLy", h.PerLy, 0, 10) ?? In($"{at}.PerYear", h.PerYear, 0, 100) ?? In($"{at}.NearStarLy", h.NearStarLy ?? 1, 1e-6, 5)
                ?? In($"{at}.ByQuality", h.ByQuality, 0, 1) ?? In($"{at}.Hull", h.Hull, 0, 10) ?? In($"{at}.Fuel", h.Fuel, 0, 1) ?? In($"{at}.Support", h.Support, 0, 1)
                ?? In($"{at}.Health", h.Health, 0, 10) ?? In($"{at}.DelayDays", h.DelayDays, 0, 36525) ?? In($"{at}.OffKm", h.OffKm, 0, 1e6)
                ?? (h.NearStarLy is not null && (h.PerLy > 0 || h.PerYear > 0) ? $"{at}.NearStarLy: não se junta a PerLy nem PerYear" : null)) is { } wrong) return wrong;
        }
        return c.Glow is { } glow ? Glow(glow) : null;
    }

    private static string? Glow(GlowRules g)
    {
        const string At = "Events.Exodus.Craft.Glow";
        if ((In($"{At}.DryKg", g.DryKg, 1, 1e15) ?? In($"{At}.Share", g.Share, 0, 1) ?? In($"{At}.BeamDeg", g.BeamDeg, 0.01, 180)) is { } bad) return bad;
        for (int i = 0; i < g.Aids.Count; i++)
        {
            if (g.Aids[i].LocationType <= 0) return $"{At}.Aids[{i}].LocationType: diga o tipo de local que é o observatório";
            if (In($"{At}.Aids[{i}].Magnitude", g.Aids[i].Magnitude, -30, 60) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Falls(FallRules x) =>
        In("Events.Falls.SeenKm", x.SeenKm, 0, 1000) ?? In("Events.Falls.NoticeKm", x.NoticeKm, 0, 1000) ?? In("Events.Falls.GoChance", x.GoChance, 0, 1)
        ?? In("Events.Falls.WillWeight", x.WillWeight, 0, 1) ?? In("Events.Falls.BusyShare", x.BusyShare, 0, 1);

    private static string? Voyages(IReadOnlyList<VoyageSpec> voyages)
    {
        if (Ids("Events.Voyages", voyages, v => v.Id) is { } bad) return bad;
        for (int i = 0; i < voyages.Count; i++)
        {
            var v = voyages[i];
            string at = $"Events.Voyages[{i}]";
            if ((In($"{at}.DepartDay", v.DepartDay, -1e8, 1e8) ?? In($"{at}.AccelerationG", v.AccelerationG, 1e-6, 1000) ?? In($"{at}.MaxVelocityC", v.MaxVelocityC, 1e-6, 0.999999)
                ?? In($"{at}.Lat", v.Lat ?? 0, -90, 90) ?? In($"{at}.Lon", v.Lon ?? 0, -180, 180)) is { } wrong) return wrong;
        }
        return null;
    }

    private static string? Life(LifeRules l)
    {
        if ((In("Life.CivilizationChance", l.CivilizationChance, 0, 1) ?? In("Life.MinAgeGyr", l.MinAgeGyr, 0, 1000) ?? In("Life.MinSurfaceTempK", l.MinSurfaceTempK, 1, 5000)
            ?? In("Life.MaxSurfaceTempK", l.MaxSurfaceTempK, l.MinSurfaceTempK, 5000) ?? In("Life.MinPressureKPa", l.MinPressureKPa, 0, 1e8)
            ?? In("Life.MaxPressureKPa", l.MaxPressureKPa, l.MinPressureKPa, 1e8) ?? In("Life.MinGasShare", l.MinGasShare, 0, 1)
            ?? In("Life.ShipAccelerationG", l.ShipAccelerationG, 1e-6, 1000) ?? In("Life.ShipMaxVelocityC", l.ShipMaxVelocityC, 1e-6, 0.999999)
            ?? Ids("Life.Stages", l.Stages, s => s.Id) ?? In("Life.InterstellarStage", l.InterstellarStage, 0, 1000)) is { } bad) return bad;
        for (int i = 0; i < l.Stages.Count; i++)
            if ((In($"Life.Stages[{i}].MinPopulation", l.Stages[i].MinPopulation, 1, 1e15) ?? In($"Life.Stages[{i}].MaxPopulation", l.Stages[i].MaxPopulation, l.Stages[i].MinPopulation, 1e15)) is { } wrong) return wrong;
        return null;
    }

    private static string? People(string at, Civilization? c, LifeRules life) => c is null ? null
        : !Slug(c.Species ?? "") ? $"{at}.Species: {SlugRule}"
        : In($"{at}.Population", c.Population, 1, 1e15) ?? In($"{at}.Stage", c.Stage, 0, Math.Max(0, life.Stages.Count - 1));

    private static string? Civilized(string at, DeclaredSystem system, LifeRules life)
    {
        for (int i = 0; i < (system.Bodies?.Count ?? 0); i++)
            if (People($"{at}.Bodies[{i}].Civilization", system.Bodies![i].Civilization, life) is { } bad) return bad;
        return null;
    }
}
