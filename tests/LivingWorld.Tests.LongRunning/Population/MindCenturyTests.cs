using System.Text.Json;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#163: cem anos de vinte vilas com a mente completa: nenhuma some, e as mortes de fome e sede por pessoa-ano e a
/// parte das horas em fome crítica ficam na faixa registrada (média ± 1,96 erros-padrão entre sementes). Regravar de propósito: <c>LW_RECORD_MIND_CENTURY=1</c>.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class MindCenturyTests
{
    public sealed record Band(double Mean, double Low, double High)
    {
        public bool Holds(double value) => value >= Low && value <= High;
        public override string ToString() => $"{Mean:F4} [{Low:F4}, {High:F4}]";
    }

    public sealed record Recorded(int Seeds, int Years, Band StarvedPerThousandPersonYears, Band HungryShare, Band WorkHoursPerAdultYear, Band TraitSpread);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static double StarvedRate(DefaultVillageCentury.Run run) => 1000 * run.Mind.Starved / run.Mind.PersonYears;

    private static Band BandOf(Func<DefaultVillageCentury.Run, double> measure)
    {
        double[] values = [.. DefaultVillageCentury.Runs.Select(measure)];
        double mean = values.Average(), error = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length);
        return new Band(mean, mean - 1.96 * error, mean + 1.96 * error);
    }

    private static readonly Lazy<Recorded> Baseline = new(() =>
    {
        string path = Path.Combine(Root(), "tests", "baselines", "mind-century.json");
        if (Environment.GetEnvironmentVariable("LW_RECORD_MIND_CENTURY") == "1")
            File.WriteAllText(path, JsonSerializer.Serialize(new Recorded(DefaultVillageCentury.Seeds, DefaultVillageCentury.CenturyYears, BandOf(StarvedRate), BandOf(r => r.Mind.HungryShare),
                BandOf(r => r.Mind.WorkHoursPerAdultYear), BandOf(r => r.Mind.TraitSpread[^1])), Json) + "\n");
        return JsonSerializer.Deserialize<Recorded>(File.ReadAllText(path))!;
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

    /// <summary>#150: a gente não fica toda igual: ao fim de cem anos o desvio dos traços está na faixa registrada e não caiu nem um décimo do
    /// que era na fundação.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Personalities_stay_as_varied_after_a_century()
    {
        InBand("desvio dos traços dos adultos no ano 100", r => r.Mind.TraitSpread[^1], Baseline.Value.TraitSpread);
        double founded = DefaultVillageCentury.Runs.Average(r => r.Mind.TraitSpread[0]), now = DefaultVillageCentury.Runs.Average(r => r.Mind.TraitSpread[^1]);
        Assert.True(now >= 0.9 * founded, $"desvio dos traços: {founded:F2} na fundação, {now:F2} em cem anos");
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
