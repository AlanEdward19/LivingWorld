namespace LivingWorld.Tests.Shared.Statistics;

/// <summary>#1339: o mesmo mundo com e sem uma regra, vila a vila: a diferença, na média, é maior que zero com 99% de certeza (t de Student). Usa o tamanho do efeito de cada
/// par, e não só o lado; contar quantos pares sobem perto do limite muda com a sorte da amostra sem que o efeito mude.</summary>
public static class PairedRise
{
    /// <summary>O t bicaudal de 99% com 19 graus de liberdade (vinte pares); com mais pares sobra.</summary>
    private const double T = 2.861;

    public static void Holds(IReadOnlyList<(double Off, double On)> pairs)
    {
        Assert.True(pairs.Count >= 20, $"{pairs.Count} pares: o t daqui pede ao menos vinte");
        double mean = pairs.Average(p => p.On - p.Off);
        double error = Math.Sqrt(pairs.Sum(p => Math.Pow(p.On - p.Off - mean, 2)) / (pairs.Count - 1) / pairs.Count);
        Assert.True(mean > T * error, $"{mean:F4} ± {error:F4}: " + string.Join(" ", pairs.Select(p => $"{p.Off:F3}→{p.On:F3}")));
    }
}
