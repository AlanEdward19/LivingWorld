using System.Text.Json;
using LivingWorld.Tests.LongRunning.Population;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#172: quanto se trabalha por 100 anos na vila padrão (20 seeds, a corrida compartilhada do século). As faixas de
/// <c>tests/baselines/labor-century.json</c> são o menor e o maior valor das 20 seeds com o casamento tardio e o serviço (#192, #173); as dez seeds do meio têm de caber.
/// A de adultos sem trabalho foi regravada com a personalidade (#150): sem ela a média é 0,82% dos adultos-ano; com ela, 0,22%.</summary>
[Trait("Category", "Century")]
[Trait("Category", "Scenario")]
public class LaborCenturyTests
{
    private static IEnumerable<DefaultVillageCentury.LaborCentury> Labors => DefaultVillageCentury.Runs.Select(r => r.Labor!);

    [Fact]
    public void Workdays_and_idle_adults_stay_in_the_recorded_band() =>
        AssertBand("labor-century.json",
        [
            ("dias_por_adulto_ano", Labors.Select(l => l.WorkDays)),
            ("adultos_sem_trabalho_no_ano", Labors.Select(l => l.Idle)),
        ]);

    /// <summary>Quem vende o dia é quem ficou sem emprego. Com a natalidade de quem casa tarde (#192) há vilas em que ninguém sobra o século inteiro,
    /// e nelas não há quem chamar. Onde sobra, em todo ano a vila tem de chamar: antes bastava uma diária por século em 18 das 20.</summary>
    [Fact]
    public void Every_year_with_hands_to_spare_the_village_hires_by_the_day_and_none_dies()
    {
        int years = 0;
        var idle = new List<string>();
        foreach (var run in DefaultVillageCentury.Runs)
        {
            Assert.True(run.Alive[^1] > 0, $"seed {run.Seed} extinta");
            for (int year = 0; year < run.Labor!.FreeHandsByYear.Length; year++)
            {
                if (run.Labor.FreeHandsByYear[year] < 1) continue; // em média, uma pessoa livre o ano todo
                years++;
                if (run.Labor.DayJobsByYear[year] == 0) idle.Add($"seed {run.Seed} ano {year + 1}: {run.Labor.FreeHandsByYear[year]:F1} livres e nenhuma diária");
            }
        }
        Assert.True(years >= DefaultVillageCentury.CenturyYears, $"só {years} anos com gente sobrando nas {DefaultVillageCentury.Seeds} vilas: a prova ficou vazia");
        Assert.True(idle.Count == 0, string.Join("\n", idle));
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
