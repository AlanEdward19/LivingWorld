namespace LivingWorld.Simulation.Observation;

/// <summary>Um desvio do baseline: a métrica, a faixa de agora, a gravada e o que ele quer dizer.</summary>
public sealed record LivelinessFinding(string Metric, LivelinessBand Now, LivelinessBand Baseline, string Meaning);

/// <summary>Compara um relatório com a faixa gravada (issue #143). Vida de menos e ruído demais reprovam, cada um por um lado; e variedade
/// não compensa vila pior: população, emprego, despensa, fome e custo em despertares são conferidos junto.
/// O que só tem um lado ruim é conferido também semente a semente: a faixa entre sementes é larga, e uma vila pior em quase todas elas cabe
/// dentro dela.</summary>
public static class LivelinessVerdict
{
    /// <summary>Uma métrica por linha da tabela da issue: a que resume a linha e tem lado morto (abaixo) e lado de ruído (acima).</summary>
    public static readonly IReadOnlyList<string> Sentinels =
    [
        "time_evenness", "day_entropy", "day_distance_1", "day_distance_7", "peer_distance", "sync_peak", "bonds", "motive_evenness",
        "life_events", "life_diversity",
    ];

    private const string LessLife = "vida de menos", WorseVillage = "a vila piorou", Population = "guard_population";

    /// <summary>As métricas com um lado ruim só. <c>Rises</c>: o ruim é subir. São comparadas semente a semente, e por isso a régua guarda o
    /// valor de cada uma.</summary>
    public static readonly IReadOnlyList<(string Metric, bool Rises, string Meaning)> OneSided =
    [
        ("bonds_outside", false, LessLife), ("isolated", true, LessLife), ("idle_unexplained", true, LessLife),
        (Population, false, WorseVillage), ("guard_employment", false, WorseVillage), ("guard_pantry_days", false, WorseVillage),
        ("guard_hunger_deaths", true, WorseVillage), ("guard_wakes_per_day", true, WorseVillage),
    ];

    public static IReadOnlyList<LivelinessFinding> Compare(
        IReadOnlyDictionary<string, LivelinessBand> baseline, IReadOnlyDictionary<string, LivelinessBand> now)
    {
        var findings = new List<LivelinessFinding>();
        foreach (string name in Sentinels) Check(name, (value, band) =>
            value.Median < band.Min ? $"abaixo da faixa: {LessLife}" : value.Median > band.Max ? "acima da faixa: ruído" : null);
        foreach (var (name, rises, meaning) in OneSided) Check(name, (value, band) =>
        {
            if (rises ? value.Median > band.Max : value.Median < band.Min) return $"fora da faixa: {meaning}";
            var (worse, pairs) = WorseSeeds(band, value, rises);
            if (pairs > 0 && worse * 10 >= pairs * 9) return $"pior em {worse} de {pairs} sementes: {meaning}";
            return name == Population && value.Min <= 0 && band.Min > 0 ? $"uma semente se extinguiu: {meaning}" : null;
        });
        return findings;

        void Check(string name, Func<LivelinessBand, LivelinessBand, string?> judge)
        {
            if (!baseline.TryGetValue(name, out var band)) return;
            string? meaning = now.TryGetValue(name, out var value) ? judge(value, band) : "a métrica sumiu do relatório";
            if (meaning is not null) findings.Add(new(name, value, band, meaning));
        }
    }

    /// <summary>Em quantas sementes o valor piorou, entre as que têm os dois lados. A regra é 18 de 20 (<c>rules/eval-criteria.md</c>): mudança
    /// qualquer embaralha as sementes, e ao acaso 18 de 20 piorariam 2 vezes em 10 mil.</summary>
    private static (int Worse, int Pairs) WorseSeeds(LivelinessBand before, LivelinessBand after, bool rises)
    {
        if (before.BySeed is not { } old || after.BySeed is not { } current || old.Count != current.Count) return (0, 0);
        var pairs = old.Zip(current).Where(p => p.First is not null && p.Second is not null).ToList();
        return (pairs.Count(p => rises ? p.Second > p.First : p.Second < p.First), pairs.Count);
    }
}
