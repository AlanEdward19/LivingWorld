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
            bands[name] = new LivelinessBand(band!["Median"]!.GetValue<double>(), band["Min"]!.GetValue<double>(), band["Max"]!.GetValue<double>())
            {
                BySeed = band["BySeed"]?.AsArray().Select(v => v?.GetValue<double>()).ToList(),
            };
        return bands;
    }

    /// <summary>Por que esta corrida não se compara com a faixa gravada, ou nulo se se compara: outras sementes e outros anos dão outros
    /// números sem que o mundo tenha mudado, e uma faixa com semente extinta aceita qualquer vila.</summary>
    public static string? WhyNotComparable(string baselineJson, string scenario, ulong firstSeed, int seeds, int years)
    {
        if (JsonNode.Parse(baselineJson) is not { } root || root["Scenarios"]?[scenario] is not { } recorded)
            return "este cenário não tem faixa gravada";
        return OtherRun(root, recorded, firstSeed, seeds, years) ?? (recorded["Metrics"]?["guard_population"]?["Min"]?.GetValue<double>() is <= 0
            ? "na faixa gravada alguma semente se extingue, então ela não serve de régua" : null);
    }

    private static string? OtherRun(JsonNode root, JsonNode recorded, ulong firstSeed, int seeds, int years)
    {
        var (first, count, span) = (root["FirstSeed"]!.GetValue<ulong>(), root["Seeds"]!.GetValue<int>(), recorded["Years"]!.GetValue<int>());
        return (first, count, span) == (firstSeed, seeds, years) ? null
            : $"a faixa gravada é de {count} sementes a partir da {first}, com {span} ano(s) cada; rode com os mesmos números para comparar";
    }

    /// <summary>O resultado de <see cref="Record"/>: o arquivo novo, ou nulo quando há desvio sem motivo, e o que dizer na tela.</summary>
    public sealed record Recording(string? Json, IReadOnlyList<string> Lines);

    /// <summary>Regrava a régua com relatórios do <c>civ-report</c>. Antes compara cada um com a faixa que está gravada: com desvio e sem
    /// <paramref name="reason"/>, nada é regravado, senão quem piora o mundo apagaria a própria prova. O motivo aceito fica no arquivo.</summary>
    public static Recording Record(string baselineJson, IEnumerable<string> reports, string? reason)
    {
        var root = JsonNode.Parse(baselineJson)!;
        var scenarios = root["Scenarios"]!.AsObject();
        var pending = scenarios.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        var lines = new List<string>();
        bool refused = false;
        foreach (string json in reports)
        {
            var report = JsonNode.Parse(json)!;
            string scenario = report["scenario"]!.GetValue<string>();
            var seeds = report["seeds"]!.AsArray();
            if (!pending.Remove(scenario)) throw new ArgumentException($"{scenario}: não é da régua, ou veio duas vezes");
            var recorded = scenarios[scenario]!;
            if (OtherRun(root, recorded, seeds[0]!["seed"]!.GetValue<ulong>(), seeds.Count, report["summary"]!["years"]!.GetValue<int>()) is { } other)
                throw new ArgumentException($"{scenario}: {other}");

            var now = OfReport(report);
            string? extinct = WhyNotComparable(baselineJson, scenario, root["FirstSeed"]!.GetValue<ulong>(), seeds.Count, recorded["Years"]!.GetValue<int>());
            var deviations = extinct is null ? LivelinessVerdict.Compare(Read(baselineJson, scenario)!, now).Select(Line).ToList() : [];
            if (extinct is not null) lines.Add($"{scenario}: regravado sem comparar, porque {extinct}");
            lines.AddRange(deviations.Select(d => $"{scenario}: {d}"));
            if (now["guard_population"].Min <= 0) lines.Add($"{scenario}: alguma semente se extingue, então a faixa nova não serve de régua");

            if (deviations.Count > 0 && string.IsNullOrWhiteSpace(reason)) { refused = true; continue; }
            if (deviations.Count > 0)
                recorded["LastAccepted"] = new JsonObject { ["Reason"] = reason!.Trim(), ["Deviations"] = new JsonArray([.. deviations.Select(d => (JsonNode)d)]) };
            recorded["Metrics"] = ToJson(now);
        }

        if (pending.Count > 0) throw new ArgumentException($"falta o relatório de {string.Join(", ", pending)}");
        return new Recording(refused ? null : root.ToJsonString(Indented) + "\n", lines);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Indented =
        new() { WriteIndented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static SortedDictionary<string, LivelinessBand> OfReport(JsonNode report)
    {
        var bands = new SortedDictionary<string, LivelinessBand>(StringComparer.Ordinal);
        var people = report["seeds"]!.AsArray().Select(s => s!["individuals"]!.AsObject()).ToList();
        foreach (string name in people.SelectMany(p => p.Select(kv => kv.Key)).Distinct())
            bands[name] = LivelinessBand.Of(people.Select(p => p[name]?.GetValue<double>()).ToList());
        return bands;
    }

    /// <summary>O valor de cada semente só fica no que <see cref="LivelinessVerdict.OneSided"/> compara aos pares.</summary>
    private static JsonObject ToJson(SortedDictionary<string, LivelinessBand> bands)
    {
        var paired = LivelinessVerdict.OneSided.Select(m => m.Metric).ToHashSet(StringComparer.Ordinal);
        var metrics = new JsonObject();
        foreach (var (name, band) in bands)
        {
            var one = new JsonObject { ["Median"] = band.Median, ["Min"] = band.Min, ["Max"] = band.Max };
            if (paired.Contains(name)) one["BySeed"] = new JsonArray([.. band.BySeed!.Select(v => (JsonNode?)v)]);
            metrics[name] = one;
        }
        return metrics;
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
        var findings = LivelinessVerdict.Compare(recorded, now);
        if (findings.Count == 0) yield return "indivíduos: dentro da faixa gravada";
        foreach (var f in findings) yield return Line(f);
    }

    private static string Line(LivelinessFinding f) => string.Create(CultureInfo.InvariantCulture,
        $"DESVIO {f.Metric}: {f.Now.Median:F3}, gravado {f.Baseline.Median:F3} [{f.Baseline.Min:F3} a {f.Baseline.Max:F3}], {f.Meaning}");
}
