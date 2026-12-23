namespace LivingWorld.Simulation.Observation;

/// <summary>Um desvio do baseline: a métrica, o lado e o que ele quer dizer.</summary>
public sealed record LivelinessFinding(string Metric, double Median, LivelinessBand Baseline, string Meaning);

/// <summary>Compara um relatório com a faixa gravada (issue #143). Vida de menos e ruído demais reprovam, cada um por um lado; e variedade
/// não compensa vila pior: população, emprego, despensa, fome e custo em despertares são conferidos junto.</summary>
public static class LivelinessVerdict
{
    /// <summary>Uma métrica por linha da tabela da issue: a que resume a linha e tem lado morto (abaixo) e lado de ruído (acima).</summary>
    public static readonly IReadOnlyList<string> Sentinels =
    [
        "time_evenness", "day_entropy", "day_distance_1", "day_distance_7", "peer_distance", "sync_peak", "bonds", "motive_evenness",
        "life_events", "life_diversity",
    ];

    /// <summary>Sinais de mundo morto que só têm um lado ruim: cair (o primeiro) ou subir (os outros).</summary>
    private static readonly string[] AliveMustNotFall = ["bonds_outside"], AliveMustNotRise = ["isolated", "idle_unexplained"];

    private static readonly string[] MustNotFall = ["guard_population", "guard_employment", "guard_pantry_days"];
    private static readonly string[] MustNotRise = ["guard_hunger_deaths", "guard_wakes_per_day"];

    public static IReadOnlyList<LivelinessFinding> Compare(
        IReadOnlyDictionary<string, LivelinessBand> baseline, IReadOnlyDictionary<string, double> medians)
    {
        var findings = new List<LivelinessFinding>();
        foreach (string name in Sentinels)
            if (Read(name) is var (value, band))
            {
                if (value < band.Min) findings.Add(new(name, value, band, "abaixo da faixa: vida de menos"));
                else if (value > band.Max) findings.Add(new(name, value, band, "acima da faixa: ruído"));
            }

        Falls(AliveMustNotFall, "abaixo da faixa: vida de menos");
        Rises(AliveMustNotRise, "acima da faixa: vida de menos");
        Falls(MustNotFall, "a vila piorou");
        Rises(MustNotRise, "a vila piorou");
        return findings;

        void Falls(string[] names, string meaning)
        {
            foreach (string name in names)
                if (Read(name) is var (value, band) && value < band.Min) findings.Add(new(name, value, band, meaning));
        }

        void Rises(string[] names, string meaning)
        {
            foreach (string name in names)
                if (Read(name) is var (value, band) && value > band.Max) findings.Add(new(name, value, band, meaning));
        }

        (double, LivelinessBand)? Read(string name) =>
            baseline.TryGetValue(name, out var band) && medians.TryGetValue(name, out double value) ? (value, band) : null;
    }
}
