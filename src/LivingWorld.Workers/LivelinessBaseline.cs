using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Workers;

/// <summary>A faixa gravada em <c>tests/baselines/npc-liveliness.json</c> (issue #143) e a comparação que o <c>civ-report</c> imprime.</summary>
public static class LivelinessBaseline
{
    public const string RelativePath = "tests/baselines/npc-liveliness.json";

    /// <summary>A faixa de um cenário, ou nulo se o arquivo não o cobre.</summary>
    public static SortedDictionary<string, LivelinessBand>? Read(string baselineJson, string scenario)
    {
        if (JsonNode.Parse(baselineJson)?["Scenarios"]?[scenario]?["Metrics"] is not JsonObject metrics) return null;
        var bands = new SortedDictionary<string, LivelinessBand>(StringComparer.Ordinal);
        foreach (var (name, band) in metrics)
            bands[name] = new LivelinessBand(band!["Median"]!.GetValue<double>(), band["Min"]!.GetValue<double>(), band["Max"]!.GetValue<double>());
        return bands;
    }

    /// <summary>Por que esta corrida não se compara com a faixa gravada, ou nulo se se compara: outras sementes e outros anos dão outros
    /// números sem que o mundo tenha mudado, e uma faixa com semente extinta aceita qualquer vila.</summary>
    public static string? WhyNotComparable(string baselineJson, string scenario, ulong firstSeed, int seeds, int years)
    {
        if (JsonNode.Parse(baselineJson) is not { } root || root["Scenarios"]?[scenario] is not { } recorded)
            return "este cenário não tem faixa gravada";
        var (first, count, span) = (root["FirstSeed"]!.GetValue<ulong>(), root["Seeds"]!.GetValue<int>(), recorded["Years"]!.GetValue<int>());
        if ((first, count, span) != (firstSeed, seeds, years))
            return $"a faixa gravada é de {count} sementes a partir da {first}, com {span} ano(s) cada; rode com os mesmos números para comparar";
        return recorded["Metrics"]?["guard_population"]?["Min"]?.GetValue<double>() is <= 0
            ? "na faixa gravada alguma semente se extingue, então ela não serve de régua" : null;
    }

    /// <summary>A seção "indivíduos" em texto: cada métrica com mediana e faixa, a mediana gravada ao lado e os desvios no fim (ou, em
    /// <paramref name="whyNot"/>, por que não há comparação).</summary>
    public static IEnumerable<string> Describe(
        IReadOnlyDictionary<string, LivelinessBand> now, IReadOnlyDictionary<string, LivelinessBand>? recorded, string? whyNot = null)
    {
        var inv = CultureInfo.InvariantCulture;
        yield return "indivíduos: mediana [mínimo a máximo entre as sementes]" + (recorded is null ? "" : " | mediana gravada");
        foreach (var (name, band) in now)
            yield return string.Create(inv, $"  {name,-28}{band.Median,9:F3} [{band.Min:F3} a {band.Max:F3}]")
                + (recorded is not null && recorded.TryGetValue(name, out var before) ? string.Create(inv, $" | {before.Median:F3}") : "");
        if (whyNot is not null) yield return $"indivíduos: sem comparação, porque {whyNot}";
        if (recorded is null || whyNot is not null) yield break;
        var findings = LivelinessVerdict.Compare(recorded, now.ToDictionary(kv => kv.Key, kv => kv.Value.Median));
        if (findings.Count == 0) yield return "indivíduos: dentro da faixa gravada";
        foreach (var f in findings)
            yield return string.Create(inv, $"DESVIO {f.Metric}: {f.Median:F3} fora de [{f.Baseline.Min:F3} a {f.Baseline.Max:F3}], {f.Meaning}");
    }
}
