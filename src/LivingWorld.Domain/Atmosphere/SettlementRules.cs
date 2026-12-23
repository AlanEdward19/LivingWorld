using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: onde gente funda uma vila (<c>Planet.Atmosphere.Settlement</c>). Com o bloco, o mundo fica na terra mais próxima da latitude e
/// longitude pedidas em que estes limites valem, e não na célula pedida: num planeta sorteado ela pode ser um pico de 6.000 m, um deserto ou mar
/// na latitude inteira. Se o planeta não tem lugar assim, vale a terra que menos foge deles. Sem o bloco, vale a célula pedida.</summary>
public sealed record SettlementRules
{
    /// <summary>Média do ano e do mês mais frio (°C). Os padrões cercam o clima temperado em que a vila do jogo foi calibrada.</summary>
    public double MinMeanC { get; init; } = 6;
    public double MaxMeanC { get; init; } = 18;
    public double MinColdestMonthC { get; init; } = -5;

    /// <summary>Chuva do ano (mm): menos não sustenta lavoura de sequeiro.</summary>
    public double MinRainMm { get; init; } = 450;
    public double MaxRainMm { get; init; } = 1600;
    public double MaxElevationM { get; init; } = 500;

    public static string? Validate(SettlementRules r)
    {
        foreach (var (name, lo, hi, min, max) in new[]
        {
            ("MinMeanC/MaxMeanC", r.MinMeanC, r.MaxMeanC, -60.0, 60.0), ("MinRainMm/MaxRainMm", r.MinRainMm, r.MaxRainMm, 0, 20_000),
        })
            if (!(lo >= min && lo <= hi && hi <= max)) return $"{name}: fora de {min} ≤ mín ≤ máx ≤ {max}";
        if (!(r.MinColdestMonthC is >= -90 and <= 60)) return "MinColdestMonthC: fora de [-90, 60]";
        return r.MaxElevationM is >= 0 and <= 10_000 ? null : "MaxElevationM: fora de [0, 10000]";
    }

    /// <summary>A célula do mapa em que a vila fica; −1 se o planeta não tem terra.</summary>
    public int Choose(TectonicMap map, PlanetClimate climate, double latitudeDeg, double longitudeDeg)
    {
        int best = -1;
        double bestMiss = double.PositiveInfinity, bestKm = double.PositiveInfinity;
        for (int i = 0; i < map.Width * map.Height; i++)
        {
            if (!map.IsLand(i)) continue;
            double lat = map.LatitudeOf(i / map.Width), lon = map.LongitudeOf(i % map.Width), elevation = map.ElevationM(i);
            int cell = climate.Geography.IndexOf(lat, lon);
            double year = 0, coldest = double.PositiveInfinity;
            for (int m = 0; m < 12; m++)
            {
                double t = climate.SeaLevelC[m][cell] - climate.Atmosphere.LapseRateCPerKm * Math.Max(0, elevation) / 1000;
                year += t / 12;
                coldest = Math.Min(coldest, t);
            }
            double rain = climate.AnnualRainMm(cell);
            // quanto falta, em passos comparáveis: 5 °C, 200 mm, 500 m
            double miss = Outside(year, MinMeanC, MaxMeanC) / 5 + Math.Max(0, MinColdestMonthC - coldest) / 5
                + Outside(rain, MinRainMm, MaxRainMm) / 200 + Math.Max(0, elevation - MaxElevationM) / 500;
            if (miss > bestMiss) continue;
            double km = Storm.DistanceKm(latitudeDeg, longitudeDeg, lat, lon, map.RadiusKm);
            if (miss == bestMiss && km >= bestKm) continue;
            (best, bestMiss, bestKm) = (i, miss, km);
        }
        return best;
    }

    private static double Outside(double v, double min, double max) => Math.Max(0, Math.Max(min - v, v - max));
}
