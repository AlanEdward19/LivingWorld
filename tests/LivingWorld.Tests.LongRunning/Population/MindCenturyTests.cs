using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#163: cem anos de vinte vilas com a mente completa: nenhuma some, e as mortes de fome e sede por pessoa-ano e a
/// parte das horas em fome crítica ficam na faixa registrada (média ± 1,96 erros-padrão entre sementes). Regravar de propósito: <c>LW_RECORD_MIND_CENTURY=1</c>.
/// <c>=hunger</c>, <c>=hours</c> e <c>=traits</c> (juntos, com vírgula) regravam só o centro dessas faixas, com a largura que já tinham (#1338); a causa vai em
/// <see cref="Band.Why"/>, de <c>LW_RECORD_WHY_HUNGER</c>, <c>LW_RECORD_WHY_HOURS</c> e <c>LW_RECORD_WHY_TRAITS</c>.
/// A faixa dos traços sai de <see cref="TraitSeeds"/> vilas: com vinte, o erro da própria gravação já era do tamanho da diferença que ela acusava.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class MindCenturyTests
{
    /// <summary>Quantas vilas entram na faixa dos traços: as vinte do século e mais quarenta, simuladas só ao regravar.</summary>
    private const int TraitSeeds = 60;

    /// <param name="Seeds">Quantas vilas gravaram a faixa, quando não são as do século.</param>
    /// <param name="Why">Por que o centro mudou desde a gravação inteira.</param>
    public sealed record Band(double Mean, double Low, double High, int? Seeds = null, string? Why = null)
    {
        /// <summary>A mesma largura em volta de outro centro.</summary>
        public Band MovedTo(double mean, string? why) => string.IsNullOrWhiteSpace(why)
            ? throw new InvalidOperationException("faixa movida sem a causa: preencha LW_RECORD_WHY_…")
            : this with { Mean = mean, Low = mean + (Low - Mean), High = mean + (High - Mean), Why = why };

        public bool Holds(double value) => value >= Low && value <= High;
        public override string ToString() => $"{Mean:F4} [{Low:F4}, {High:F4}]";
    }

    public sealed record Recorded(int Seeds, int Years, Band StarvedPerThousandPersonYears, Band HungryShare, Band WorkHoursPerAdultYear, Band TraitSpread);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static double StarvedRate(DefaultVillageCentury.Run run) => 1000 * run.Mind.Starved / run.Mind.PersonYears;

    private static Band BandOf(Func<DefaultVillageCentury.Run, double> measure) => BandOf([.. DefaultVillageCentury.Runs.Select(measure)]);

    private static Band TraitBand()
    {
        ulong[] seeds = [.. Enumerable.Range(DefaultVillageCentury.Seeds + 1, TraitSeeds - DefaultVillageCentury.Seeds).Select(seed => (ulong)seed)];
        double[] more = ParallelSeeds.Map(seeds, seed => DefaultVillageCentury.TraitSpreadAfter(seed, DefaultVillageCentury.CenturyYears).Now);
        return BandOf([.. DefaultVillageCentury.Runs.Select(r => r.Mind.TraitSpread[^1]), .. more]) with { Seeds = TraitSeeds };
    }

    private static Band BandOf(double[] values)
    {
        double mean = values.Average(), error = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length);
        return new Band(mean, mean - 1.96 * error, mean + 1.96 * error);
    }

    private static readonly Lazy<Recorded> Baseline = new(() =>
    {
        string path = Path.Combine(Root(), "tests", "baselines", "mind-century.json");
        if (Environment.GetEnvironmentVariable("LW_RECORD_MIND_CENTURY") == "1")
            File.WriteAllText(path, JsonSerializer.Serialize(new Recorded(DefaultVillageCentury.Seeds, DefaultVillageCentury.CenturyYears, BandOf(StarvedRate), BandOf(r => r.Mind.HungryShare),
                BandOf(r => r.Mind.WorkHoursPerAdultYear), TraitBand()), Json) + "\n");
        var recorded = JsonSerializer.Deserialize<Recorded>(File.ReadAllText(path))!;
        string[] moved = (Environment.GetEnvironmentVariable("LW_RECORD_MIND_CENTURY") ?? "").Split(',');
        if (moved.Contains("hunger"))
            recorded = recorded with { HungryShare = recorded.HungryShare.MovedTo(DefaultVillageCentury.Runs.Average(r => r.Mind.HungryShare), Environment.GetEnvironmentVariable("LW_RECORD_WHY_HUNGER")) };
        if (moved.Contains("hours"))
            recorded = recorded with { WorkHoursPerAdultYear = recorded.WorkHoursPerAdultYear.MovedTo(DefaultVillageCentury.Runs.Average(r => r.Mind.WorkHoursPerAdultYear), Environment.GetEnvironmentVariable("LW_RECORD_WHY_HOURS")) };
        if (moved.Contains("traits"))
            recorded = recorded with { TraitSpread = recorded.TraitSpread.MovedTo(TraitBand().Mean, Environment.GetEnvironmentVariable("LW_RECORD_WHY_TRAITS")) };
        if (moved.Contains("hunger") || moved.Contains("hours") || moved.Contains("traits")) File.WriteAllText(path, JsonSerializer.Serialize(recorded, Json) + "\n");
        return recorded;
    });

    [Fact, Trait("Category", "Scenario")]
    public void No_village_dies_out_in_a_century() =>
        Assert.All(DefaultVillageCentury.Runs, r => Assert.True(DefaultVillageCentury.MinimumAlive(r, DefaultVillageCentury.CenturyYears) > 1, $"seed {r.Seed} se extinguiu"));

    [Fact, Trait("Category", "Scenario")]
    public void Starvation_per_person_year_stays_in_the_recorded_band()
    {
        InBand("mortes de fome e sede por mil pessoas-ano", StarvedRate, Baseline.Value.StarvedPerThousandPersonYears);
        InBand("parte das horas em fome crítica", r => r.Mind.HungryShare, Baseline.Value.HungryShare);
    }

    /// <summary>#146: o luto não derruba a economia: as horas de trabalho por adulto-ano ficam na faixa registrada.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Work_hours_per_adult_year_stay_in_the_recorded_band() =>
        InBand("horas de trabalho por adulto-ano", r => r.Mind.WorkHoursPerAdultYear, Baseline.Value.WorkHoursPerAdultYear);

    /// <summary>#150: a gente não fica toda igual: ao fim de cem anos o desvio dos traços está na faixa registrada.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Personalities_stay_as_varied_after_a_century() =>
        InBand("desvio dos traços dos adultos no ano 100", r => r.Mind.TraitSpread[^1], Baseline.Value.TraitSpread);

    /// <summary>#150: a exigência que não depende de gravação: cem anos depois, a vila não é menos variada do que ela mesma na fundação.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Personalities_are_no_less_varied_than_at_the_founding()
    {
        var (fell, report) = Fell([.. DefaultVillageCentury.Runs.Select(r => (r.Mind.TraitSpread[0], r.Mind.TraitSpread[^1]))]);
        Assert.False(fell, report);
    }

    /// <summary>A mesma conta pega o defeito que guarda: dez anos de uma deriva que leva todo mundo para o meio reprovam, e os mesmos dez anos sem ela passam.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void The_founding_check_catches_a_drift_that_flattens_everyone()
    {
        const int years = 10;
        var flattened = ParallelSeeds.Map(1, DefaultVillageCentury.Seeds, seed => DefaultVillageCentury.TraitSpreadAfter(seed, years, flattened: true));
        var plain = DefaultVillageCentury.Runs.Select(r => (Founded: r.Mind.TraitSpread[0], Now: r.Mind.TraitSpread[years / 10])).ToArray();
        Assert.Equal(plain.Select(v => v.Founded), flattened.Select(v => v.Founded)); // as mesmas vilas
        var (bad, badReport) = Fell(flattened);
        var (good, goodReport) = Fell(plain);
        Assert.True(bad, $"não pegou: {badReport}");
        Assert.False(good, goodReport);
    }

    /// <summary>A vila contra ela mesma: caiu quando a queda média passa de dois erros-padrão da própria amostra. Sem a folga, um mundo que só sorteia outro
    /// número reprovava uma vez em sete.</summary>
    private static (bool Fell, string Report) Fell((double Founded, double Now)[] villages)
    {
        double[] change = [.. villages.Select(v => v.Now - v.Founded)];
        double mean = change.Average(), error = Math.Sqrt(change.Sum(c => (c - mean) * (c - mean)) / (change.Length - 1) / change.Length);
        return (mean < -2 * error, $"desvio dos traços: {villages.Average(v => v.Founded):F4} na fundação, {villages.Average(v => v.Now):F4} depois; mudou {mean:F4}, erro {error:F4}");
    }

    private static void InBand(string what, Func<DefaultVillageCentury.Run, double> measure, Band recorded)
    {
        double now = DefaultVillageCentury.Runs.Average(measure);
        Assert.True(recorded.Holds(now), $"{what}: {now:F4}; registrado {recorded}");
    }

    private static string Root()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "LivingWorld.sln")) && !Directory.Exists(Path.Combine(dir, "tests", "baselines"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }
}
