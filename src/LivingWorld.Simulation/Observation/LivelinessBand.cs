namespace LivingWorld.Simulation.Observation;

/// <summary>A faixa de uma métrica de vivacidade entre as seeds (issue #143): mediana, mínimo e máximo. O limiar é a própria distribuição do
/// mundo gravado, nunca um número escolhido. Abaixo dela o mundo morreu; acima, virou ruído.</summary>
public readonly record struct LivelinessBand(double Median, double Min, double Max)
{
    public bool Contains(double value) => value >= Min && value <= Max;

    public static SortedDictionary<string, LivelinessBand> Of(IReadOnlyList<SeedRun> runs)
    {
        var result = new SortedDictionary<string, LivelinessBand>(StringComparer.Ordinal);
        var people = runs.Where(r => r.Individuals is not null).Select(r => r.Individuals!).ToList();
        foreach (string name in people.SelectMany(p => p.Keys).Distinct())
        {
            var values = people.Where(p => p.ContainsKey(name)).Select(p => p[name]).Order().ToList();
            int mid = values.Count / 2;
            result[name] = new LivelinessBand(values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2, values[0], values[^1]);
        }

        return result;
    }
}
