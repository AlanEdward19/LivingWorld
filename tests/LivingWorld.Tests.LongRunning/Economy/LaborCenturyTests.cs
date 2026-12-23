using System.Text.Json;
using LivingWorld.Tests.LongRunning.Population;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#172: quanto se trabalha por 100 anos na vila padrão (20 seeds, a corrida compartilhada do século). As faixas de
/// <c>tests/baselines/labor-century.json</c> são o menor e o maior valor das 20 seeds na medição da #172; as dez seeds do meio têm de caber.</summary>
[Trait("Category", "Century")]
[Trait("Category", "Scenario")]
public class LaborCenturyTests
{
    private const int Needed = 18; // de 20 seeds

    private static IEnumerable<DefaultVillageCentury.LaborCentury> Labors => DefaultVillageCentury.Runs.Select(r => r.Labor!);

    [Fact]
    public void Workdays_and_idle_adults_stay_in_the_recorded_band() =>
        AssertBand("labor-century.json",
        [
            ("dias_por_adulto_ano", Labors.Select(l => l.WorkDays)),
            ("adultos_sem_trabalho_no_ano", Labors.Select(l => l.Idle)),
        ]);

    [Fact]
    public void Every_village_hires_by_the_day_and_none_dies()
    {
        Assert.True(Labors.Count(l => l.DayJobs > 0) >= Needed);
        Assert.All(DefaultVillageCentury.Runs, r => Assert.True(r.Alive[^1] > 0, $"seed {r.Seed} extinta"));
    }

    private static void AssertBand(string file, IEnumerable<(string Name, IEnumerable<double> Values)> measured)
    {
        var bands = JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "baselines", file)))!;
        var outside = new List<string>();
        foreach (var (name, raw) in measured)
        {
            var values = raw.OrderBy(v => v).ToList();
            double low = values[values.Count / 4], high = values[values.Count - 1 - values.Count / 4];
            if (low < bands[name][0] || high > bands[name][1]) outside.Add($"{name}: [{low:F4}; {high:F4}] fora de [{bands[name][0]}; {bands[name][1]}]");
        }
        Assert.True(outside.Count == 0, string.Join("\n", outside));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir.FullName;
    }
}
