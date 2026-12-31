namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>Aceite da #192 na vila padrão, 20 seeds × 100 anos (corrida compartilhada do século): casa-se tarde, parte das pessoas
/// nunca casa e a natalidade fica na faixa pré-industrial. Faixas publicadas em <c>docs/domain/late-marriage.md</c>.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class MarriageCustomCenturyTests
{
    /// <summary>Natalidade bruta da Inglaterra 1541–1871 (Wrigley &amp; Schofield 1981), por mil e por ano. O teto é o maior quinquênio da série revista
    /// (1821; Wrigley, Davies, Oeppen e Schofield 1997, apêndice 9), que o 40 de antes arredondava. Trocado na #205 com o aval do dono.</summary>
    private const double LowBirthRate = 30, HighBirthRate = 40.22;

    /// <summary>População média mínima no ano 100, a referência da issue.</summary>
    private const double MinimumMeanPopulation = 126;

    private static List<NuptialityTally> All => DefaultVillageCentury.Runs.Select(r => r.Nuptiality!).ToList();

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_crude_birth_rate_stays_in_the_published_band()
    {
        double rate = 1000.0 * All.Sum(t => t.Births) / All.Sum(t => t.PersonYears);
        Assert.InRange(rate, LowBirthRate, HighBirthRate);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Women_first_marry_at_twenty_two_or_later_at_the_median()
    {
        var ages = All.SelectMany(t => t.WomenFirstMarriageAges).OrderBy(a => a).ToList();
        Assert.True(ages.Count >= 200, $"só {ages.Count} primeiros casamentos");
        Assert.True(ages[ages.Count / 2] >= 22, $"mediana {ages[ages.Count / 2]:F1} anos");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Between_five_and_twenty_percent_never_marry()
    {
        double share = All.Sum(t => t.NeverMarried) / (double)All.Sum(t => t.AtCelibacyAge);
        Assert.InRange(share, 0.05, 0.20);
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void No_village_dies_and_the_mean_population_holds()
    {
        Assert.All(DefaultVillageCentury.Runs, r => Assert.True(r.Alive[^1] > 0, $"seed {r.Seed} extinta"));
        double mean = DefaultVillageCentury.Runs.Average(r => r.Alive[^1]);
        Assert.True(mean >= MinimumMeanPopulation, $"população média {mean:F1} no ano 100");
    }

    /// <summary>A mesma vila sem o costume, que é a de todo mundo que não o declara: nenhuma morre, a população se mantém e casa-se mais cedo.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Without_the_custom_no_village_dies_and_people_marry_younger()
    {
        var plain = DefaultVillageCentury.Runs.Select(r => r.Plain!).ToList();
        Assert.All(DefaultVillageCentury.Runs, r => Assert.True(r.Plain!.Alive[^1] > 0, $"seed {r.Seed} extinta sem o costume"));
        double mean = plain.Average(p => p.Alive[^1]);
        Assert.True(mean >= MinimumMeanPopulation, $"população média {mean:F1} no ano 100 sem o costume");
        Assert.True(Median(plain.Select(p => p.Nuptiality)) < Median(All), $"{Median(plain.Select(p => p.Nuptiality)):F1} contra {Median(All):F1} anos");
    }

    private static double Median(IEnumerable<NuptialityTally> tallies)
    {
        var ages = tallies.SelectMany(t => t.WomenFirstMarriageAges).OrderBy(a => a).ToList();
        return ages[ages.Count / 2];
    }
}
