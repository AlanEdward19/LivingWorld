namespace LivingWorld.Simulation.Invention;

/// <summary>Contadores de uma maquete de carga. Cada rodada move uma carga da banca para a casa.
/// O custo é o trabalho de fabricar a peça mais as idas previstas em quatro compras parecidas.</summary>
internal static class TripModel
{
    internal const int TripLimit = 8;
    private const int Purchases = 4;

    internal readonly record struct Prediction(int Trips, long LeftGrams, long TotalMinutes)
    {
        internal bool Finished => LeftGrams == 0;
    }

    internal static Prediction Run(long grams, long capacityGrams, int roundTripMinutes, int buildMinutes)
    {
        if (grams <= 0 || capacityGrams <= 0 || roundTripMinutes <= 0 || buildMinutes < 0)
            return new(0, Math.Max(1, grams), long.MaxValue);

        long remaining = grams;
        int trips = 0;
        while (remaining > 0 && trips < TripLimit)
        {
            remaining -= Math.Min(remaining, capacityGrams);
            trips++;
        }

        return new(trips, remaining, buildMinutes + (long)Purchases * trips * roundTripMinutes);
    }

    internal static bool Prefers(Prediction alternative, Prediction incumbent)
    {
        if (alternative.Finished != incumbent.Finished) return alternative.Finished;
        if (alternative.LeftGrams != incumbent.LeftGrams) return alternative.LeftGrams < incumbent.LeftGrams;
        return alternative.TotalMinutes < incumbent.TotalMinutes;
    }
}
