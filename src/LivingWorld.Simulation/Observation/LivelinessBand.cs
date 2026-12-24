namespace LivingWorld.Simulation.Observation;

/// <summary>A faixa de uma métrica de vivacidade entre as seeds (issue #143): mediana, mínimo e máximo. O limiar é a própria distribuição do
/// mundo gravado, nunca um número escolhido. Abaixo dela o mundo morreu; acima, virou ruído.</summary>
public readonly record struct LivelinessBand(double Median, double Min, double Max)
{
    /// <summary>O valor de cada semente, na ordem delas (nulo em quem não teve a métrica); nulo quando a faixa não os guarda.</summary>
    public IReadOnlyList<double?>? BySeed { get; init; }

    public bool Contains(double value) => value >= Min && value <= Max;

    public static SortedDictionary<string, LivelinessBand> Of(IReadOnlyList<SeedRun> runs)
    {
        var result = new SortedDictionary<string, LivelinessBand>(StringComparer.Ordinal);
        var people = runs.OrderBy(r => r.Seed).Select(r => r.Individuals).ToList();
        foreach (string name in people.OfType<IReadOnlyDictionary<string, double>>().SelectMany(p => p.Keys).Distinct())
            result[name] = Of(people.Select(p => p is not null && p.TryGetValue(name, out double value) ? value : (double?)null).ToList());
        return result;
    }

    /// <summary>A faixa de uma lista com um valor por semente (pelo menos um presente).</summary>
    public static LivelinessBand Of(IReadOnlyList<double?> bySeed)
    {
        var values = bySeed.OfType<double>().Order().ToList();
        int mid = values.Count / 2;
        double median = values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
        return new LivelinessBand(median, values[0], values[^1]) { BySeed = bySeed };
    }
}
