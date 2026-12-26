using System.Globalization;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>#583: os bytes alocados se contam no processo inteiro, para o motor não esconder trabalho em outra thread; por isso o que não é do motor também entra.
/// O mundo é o mesmo a cada medida, então o que é do motor se repete, e o de fora só soma uma vez: acima do limite, mede de novo,
/// e vale a maior conta da thread do motor mais a menor parte das outras. O limite é o mesmo, e o que a thread do motor gastou nunca sai da conta.</summary>
public sealed record SteadyAllocation(double BytesPerTick, string Seen)
{
    public const int Attempts = 3;

    /// <param name="limit">Dentro dele, uma medida basta.</param>
    /// <param name="measure">Bytes por tick do processo e os da própria thread do motor, que entram sempre.</param>
    public static SteadyAllocation Of(double limit, Func<(double Process, double Own)> measure)
    {
        double own = 0, others = double.PositiveInfinity;
        var seen = new List<string>();
        for (int i = 0; i < Attempts && own + others > limit; i++)
        {
            var (process, mine) = measure();
            (own, others) = (Math.Max(own, mine), Math.Min(others, Math.Max(0, process - mine)));
            seen.Add(string.Create(CultureInfo.InvariantCulture, $"{process:F0} no processo, {mine:F0} na thread do motor"));
        }
        return new SteadyAllocation(own + others, string.Join("; ", seen));
    }
}
