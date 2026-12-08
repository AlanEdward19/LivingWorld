using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Tectonics;

/// <summary>#310: onde o mapa local fica no planeta e o que ele herda da tectônica. <see cref="Relief"/> é o que o gerador do
/// mapa local lê (altitude da base em degraus de <see cref="TectonicsRules.AltitudeStepM"/> e a amplitude do relevo local);
/// forma, rocha, vulcão e sismo ficam aqui para a #308 (subsolo) e para os eventos de terremoto e erupção.</summary>
public sealed record TectonicSite(int Cell, double LatitudeDeg, double LongitudeDeg, double ElevationM, Landform Landform,
    RockType Rock, bool Volcanic, double Seismicity, MapRelief Relief);

public static partial class PlanetTectonics
{
    /// <summary>Degraus de relevo local do mapa de hoje (o sorteio de 0 a 9 por célula): o teto da amplitude herdada.</summary>
    public const int MaxLocalReliefSteps = 9;

    /// <summary>O lugar do mapa local: a célula da latitude e longitude pedidas; se ali for mar, a terra mais próxima na mesma
    /// latitude (o tempo do lugar segue valendo). Falha se a latitude inteira é mar. A base do mapa é a altitude da célula em
    /// degraus; a amplitude do relevo local é a diferença entre a terra mais alta e a mais baixa da vizinhança (3 × 3), em
    /// degraus, até <see cref="MaxLocalReliefSteps"/>: serra dá mapa acidentado, planície dá mapa plano.</summary>
    public static Result<TectonicSite> Site(TectonicMap map, TectonicsRules rules, double latitudeDeg, double longitudeDeg)
    {
        int row = map.RowOf(latitudeDeg), col = map.ColumnOf(longitudeDeg);
        int found = -1;
        for (int offset = 0; offset <= map.Width / 2 && found < 0; offset++)
            foreach (int c in new[] { col - offset, col + offset })
            {
                int wrapped = ((c % map.Width) + map.Width) % map.Width, i = row * map.Width + wrapped;
                if (map.IsLand(i)) { found = i; break; }
            }
        if (found < 0)
            return Result<TectonicSite>.Fail($"Tectonics: nenhuma terra na latitude {latitudeDeg} (o mapa local cairia no mar)");

        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        int fr = found / map.Width, fc = found % map.Width;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int r = fr + dy;
                if (r < 0 || r >= map.Height) continue;
                int i = r * map.Width + ((fc + dx) % map.Width + map.Width) % map.Width;
                if (!map.IsLand(i)) continue;
                lo = Math.Min(lo, map.ElevationM(i));
                hi = Math.Max(hi, map.ElevationM(i));
            }
        double elevation = map.ElevationM(found);
        int baseSteps = (int)Math.Round(elevation / rules.AltitudeStepM, MidpointRounding.AwayFromZero);
        int reliefSteps = Math.Min(MaxLocalReliefSteps, (int)Math.Round((hi - lo) / rules.AltitudeStepM, MidpointRounding.AwayFromZero));
        return Result<TectonicSite>.Ok(new TectonicSite(found, map.LatitudeOf(fr), map.LongitudeOf(fc), elevation,
            map.LandformAt(found), map.RockAt(found), map.IsVolcanic(found), map.Seismicity(found),
            new MapRelief(Math.Max(0, baseSteps), reliefSteps)));
    }

    /// <summary>Limites físicos do dado; fora deles o cenário falha apontando o campo (relativo a <c>Tectonics.</c>).</summary>
    public static string? Validate(TectonicsRules r)
    {
        if (r.Plates is { } plates)
        {
            if (plates.Count is < 1 or > 64) return "Plates: de 1 a 64 placas";
            for (int k = 0; k < plates.Count; k++)
            {
                var p = plates[k];
                if (!(p.CenterLatDeg is >= -90 and <= 90) || !double.IsFinite(p.CenterLonDeg)) return $"Plates[{k}]: centro inválido";
                if (!(p.SpeedCmPerYear is >= 0 and <= 30) || !double.IsFinite(p.HeadingDeg)) return $"Plates[{k}]: velocidade fora de [0, 30] cm/ano";
            }
            if (r.ContinentalFraction > 0 && !plates.Any(p => p.Continental)) return "Plates: ContinentalFraction > 0 sem placa continental";
        }
        else if (r.PlateCount is < 1 or > 64) return "PlateCount: fora de [1, 64]";
        if (!(r.ContinentalFraction is >= 0 and <= 1)) return "ContinentalFraction: fora de [0, 1]";
        if (!(r.ContinentalPlateFraction is >= 0 and <= 1)) return "ContinentalPlateFraction: fora de [0, 1]";
        if (!(r.MinPlateSpeedCmPerYear >= 0 && r.MinPlateSpeedCmPerYear <= r.MaxPlateSpeedCmPerYear && r.MaxPlateSpeedCmPerYear <= 30))
            return "MinPlateSpeedCmPerYear/MaxPlateSpeedCmPerYear: fora de 0 ≤ mín ≤ máx ≤ 30";
        if (r.HotspotCount is < 0 or > 100) return "HotspotCount: fora de [0, 100]";
        if (r.GridLongitudeCells is < 16 or > 1440 || r.GridLatitudeCells is < 8 or > 720) return "GridLongitudeCells/GridLatitudeCells: fora de [16, 1440] × [8, 720]";
        if (!(r.SiteLongitudeDeg is >= -180 and <= 180)) return "SiteLongitudeDeg: fora de [-180, 180]";
        foreach (var (name, v) in new[] { ("ContinentElevationM", r.ContinentElevationM), ("InteriorReliefM", r.InteriorReliefM),
            ("ShelfDepthM", r.ShelfDepthM), ("RidgeDepthM", r.RidgeDepthM), ("SubsidenceMPerSqrtMyr", r.SubsidenceMPerSqrtMyr),
            ("MaxOceanDepthM", r.MaxOceanDepthM), ("CollisionUpliftMPerCmPerYear", r.CollisionUpliftMPerCmPerYear),
            ("ArcUpliftMPerCmPerYear", r.ArcUpliftMPerCmPerYear), ("TrenchDepthM", r.TrenchDepthM), ("RiftDepthM", r.RiftDepthM),
            ("HotspotUpliftM", r.HotspotUpliftM), ("MountainUpliftM", r.MountainUpliftM), ("MaxElevationM", r.MaxElevationM) })
            if (!(v is >= 0 and <= 20_000)) return $"{name}: fora de [0, 20000]";
        foreach (var (name, v) in new[] { ("MarginWidthKm", r.MarginWidthKm), ("CollisionHalfWidthKm", r.CollisionHalfWidthKm),
            ("ArcHalfWidthKm", r.ArcHalfWidthKm), ("ArcMaxKm", r.ArcMaxKm), ("TrenchHalfWidthKm", r.TrenchHalfWidthKm),
            ("RiftHalfWidthKm", r.RiftHalfWidthKm), ("HotspotRadiusKm", r.HotspotRadiusKm), ("SeismicBeltKm", r.SeismicBeltKm),
            ("NoiseScaleKm", r.NoiseScaleKm) })
            if (!(v is > 0 and <= 20_000)) return $"{name}: fora de (0, 20000]";
        if (!(r.ArcGapKm >= 0 && r.ArcGapKm <= r.ArcMaxKm)) return "ArcGapKm: fora de [0, ArcMaxKm]";
        if (!(r.MaxOceanAgeMyr is > 0 and <= 4600) || !(r.RidgeMaxAgeMyr >= 0 && r.RidgeMaxAgeMyr <= r.MaxOceanAgeMyr))
            return "MaxOceanAgeMyr/RidgeMaxAgeMyr: fora de 0 ≤ dorsal ≤ máx ≤ 4600";
        if (!(r.CratonAgeMyr is >= 0 and <= 4600)) return "CratonAgeMyr: fora de [0, 4600]";
        if (!(r.DivergentSeismicShare is >= 0 and <= 1) || !(r.BoundaryWarp is >= 0 and <= 1) || !(r.CoastWarp is >= 0 and <= 1))
            return "DivergentSeismicShare/BoundaryWarp/CoastWarp: fora de [0, 1]";
        if (!(r.AltitudeStepM is > 0 and <= 10_000)) return "AltitudeStepM: fora de (0, 10000]";
        return null;
    }
}
