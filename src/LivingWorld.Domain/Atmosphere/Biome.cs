namespace LivingWorld.Domain.Atmosphere;

/// <summary>#311: bioma em escala de planeta. O id é contrato da rota <c>/planet/{bodyId}/surface</c>: só acrescentar no fim. Não é
/// o bioma do mapa local (<c>BiomeIds</c> do cenário).</summary>
public enum Biome : byte
{
    Ocean = 0,
    SeaIce = 1,
    IceSheet = 2,
    Tundra = 3,
    BorealForest = 4,
    TemperateForest = 5,
    TemperateRainforest = 6,
    Mediterranean = 7,
    Steppe = 8,
    ColdDesert = 9,
    HotDesert = 10,
    Savanna = 11,
    TropicalSeasonalForest = 12,
    TropicalRainforest = 13,
}

/// <summary>#311: o bioma que a temperatura e a chuva de cada mês dão, pelos limiares de Köppen–Geiger (Peel, Finlayson e McMahon
/// 2007): seco quando a chuva do ano não paga a evaporação, depois o frio do mês mais quente e do mais frio.</summary>
public static class BiomeClassifier
{
    /// <param name="tempC">Temperatura do chão nos 12 meses.</param>
    /// <param name="rainMm">Chuva nos 12 meses (mm no mês).</param>
    public static Biome OfLand(ReadOnlySpan<double> tempC, ReadOnlySpan<double> rainMm)
    {
        double annual = 0, total = 0, warmest = double.NegativeInfinity, coldest = double.PositiveInfinity, driest = double.PositiveInfinity;
        for (int m = 0; m < 12; m++)
        {
            annual += tempC[m] / 12; total += rainMm[m];
            warmest = Math.Max(warmest, tempC[m]); coldest = Math.Min(coldest, tempC[m]);
            driest = Math.Min(driest, rainMm[m]);
        }
        if (warmest < 0) return Biome.IceSheet;
        if (warmest < 10) return Biome.Tundra;

        // chuva na metade quente do ano (os seis meses mais quentes seguidos)
        int start = 0; double best = double.NegativeInfinity;
        for (int s = 0; s < 12; s++)
        {
            double sum = 0;
            for (int k = 0; k < 6; k++) sum += tempC[(s + k) % 12];
            if (sum > best) { best = sum; start = s; }
        }
        double warmRain = 0, summerDriest = double.PositiveInfinity, winterWettest = 0;
        int warmMonths = 0;
        for (int k = 0; k < 12; k++)
        {
            double rain = rainMm[(start + k) % 12];
            if (k < 6) { warmRain += rain; summerDriest = Math.Min(summerDriest, rain); }
            else winterWettest = Math.Max(winterWettest, rain);
            if (tempC[k] >= 10) warmMonths++;
        }
        double share = total > 0 ? warmRain / total : 0;
        double threshold = 10 * (2 * annual + (share >= 0.7 ? 28 : share <= 0.3 ? 0 : 14));
        if (total < threshold)
        {
            if (total >= threshold / 2) return annual >= 22 ? Biome.Savanna : Biome.Steppe; // BSh quente: savana seca (Sahel)
            return annual >= 18 ? Biome.HotDesert : Biome.ColdDesert;
        }
        if (coldest >= 18)
            return driest >= 60 ? Biome.TropicalRainforest : driest >= 100 - total / 25 ? Biome.TropicalSeasonalForest : Biome.Savanna;
        if (warmMonths < 4) return Biome.BorealForest;
        if (coldest < -12) return Biome.BorealForest;
        if (coldest > 0 && summerDriest < 40 && summerDriest < winterWettest / 3 && share < 0.4) return Biome.Mediterranean;
        return coldest > 0 && total >= 1500 && warmest < 22 ? Biome.TemperateRainforest : Biome.TemperateForest;
    }
}
