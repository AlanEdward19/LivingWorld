using System.Text.Json.Nodes;
using LivingWorld.Domain.Population.Family;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>Aceite da #173 na vila padrão, 20 seeds × 100 anos (corrida compartilhada do século): mais irmãos criados em casas
/// diferentes do que antes da regra, e nenhuma cidade-filha nasce abaixo do mínimo declarado.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class KinCenturyTests
{
    private static string Baseline()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "baselines", "siblings-apart.json");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void More_siblings_grow_up_apart_than_before_and_the_share_stays_in_the_recorded_band()
    {
        var baseline = JsonNode.Parse(File.ReadAllText(Baseline()))!;
        double before = baseline["Before"]!["Share"]!.GetValue<double>(), low = baseline["Band"]!["Low"]!.GetValue<double>(), high = baseline["Band"]!["High"]!.GetValue<double>();
        Assert.True(low > before, "a faixa precisa ficar acima da fração de antes da regra");
        var all = DefaultVillageCentury.Runs.Select(r => r.Kin!).ToList();
        Assert.InRange(all.Sum(k => k.SiblingPairsApart) / (double)all.Sum(k => k.SiblingPairs), low, high);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void No_daughter_city_is_born_below_the_declared_minimum()
    {
        foreach (var run in DefaultVillageCentury.Runs)
            Assert.All(run.Kin!.FoundedSizes, size => Assert.True(size >= KinRules.Default.FoundingPeople, $"seed {run.Seed}: cidade-filha com {size} pessoas"));
    }
}
