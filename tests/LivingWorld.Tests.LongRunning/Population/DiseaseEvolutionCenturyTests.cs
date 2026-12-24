using System.Text.Json;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#166: as doenças que nascem na vila padrão em 100 anos, nas 20 seeds da corrida compartilhada. A distribuição medida
/// fica em <c>tests/baselines/world-diseases.json</c> (uma linha por seed).</summary>
[Trait("Category", "Century")]
public class DiseaseEvolutionCenturyTests
{
    [Fact]
    public void In_a_century_new_diseases_stay_and_vanish_and_the_village_survives_them()
    {
        var runs = DefaultVillageCentury.Runs;
        string summary = string.Join("\n", runs.Select(r => $"seed {r.Seed}: {r.Diseases}"));

        Assert.True(runs.All(r => r.Alive.Min() > 0), "vila extinta\n" + summary);
        Assert.True(runs.Any(r => r.Diseases.Endemic > 0), "nenhuma doença nova ficou\n" + summary);
        Assert.True(runs.Any(r => r.Diseases.RecognizedExtinct > 0), "nenhuma doença nova sumiu\n" + summary);

        // a distribuição: quantas o povo reconheceu no século, no total das seeds, perto do que foi medido
        var baseline = JsonSerializer.Deserialize<WorldDiseaseCount[]>(File.ReadAllText(RepoPath("tests", "baselines", "world-diseases.json")))!;
        Assert.Equal(runs.Count, baseline.Length);
        double measured = runs.Sum(r => r.Diseases.Recognized), recorded = baseline.Sum(b => b.Recognized);
        Assert.True(measured >= recorded / 2 && measured <= recorded * 2, $"reconhecidas {measured}, gravado {recorded}\n{summary}");
    }

    private static string RepoPath(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return Path.Combine([dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado"), .. parts]);
    }
}
