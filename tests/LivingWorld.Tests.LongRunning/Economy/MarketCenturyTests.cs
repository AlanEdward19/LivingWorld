using System.Text.Json;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.LongRunning.Population;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#170: salário, preço e mobilidade social por 100 anos na vila padrão (20 seeds, a corrida compartilhada do século). As faixas de
/// <c>tests/baselines/market-century.json</c> são o menor e o maior valor das 20 seeds com a #168, a #170 e a #171 ligadas; as dez seeds do meio têm de caber.
/// A de habilidade e salário foi regravada com a personalidade (#150): o zelo separa a perícia dos colegas, e a correlação média foi de 0,60 a 0,70.</summary>
[Trait("Category", "Century")]
[Trait("Category", "Scenario")]
public class MarketCenturyTests
{
    private const int Needed = 18; // de 20 seeds

    private static IEnumerable<DefaultVillageCentury.MarketCentury> Markets => DefaultVillageCentury.Runs.Select(r => r.Market!);
    private static long Total(EconomyTally.Sample s) => s.Wallets + s.Farm + s.Forge + s.Other + s.Cities;

    [Fact]
    public void The_more_skilled_earn_more_within_the_recorded_band()
    {
        Assert.True(Markets.Count(m => m.SkillPay > 0) >= Needed, string.Join(" ", Markets.Select(m => m.SkillPay.ToString("F3"))));
        AssertBand("market-century.json", [("habilidade_salario", Markets.Select(m => m.SkillPay))]);
    }

    [Fact]
    public void Mobility_inequality_and_where_the_coin_sits_stay_in_the_recorded_band() =>
        AssertBand("market-century.json",
        [
            ("berco_riqueza_aos_40", Markets.Select(m => m.Mobility)),
            ("donos_nascidos_pobres", Markets.Select(m => m.PoorOwners / (double)Math.Max(1, m.PoorBorn))),
            ("donos_nascidos_ricos", Markets.Select(m => m.RichOwners / (double)Math.Max(1, m.RichBorn))),
            ("gini_ano_100", Markets.Select(m => m.Coin[^1].GiniAdults)),
            ("carteiras_ano_100", Markets.Select(m => 100.0 * m.Coin[^1].Wallets / Total(m.Coin[^1]))),
        ]);

    /// <summary>A faixa do berço inclui o zero, porque uma vila sozinha pode não ter vantagem nenhuma. No conjunto das vilas ela tem de aparecer: quem
    /// nasce em casa rica é mais rico aos 40, com o intervalo de 95% da média (t de Student, 19 graus de liberdade) inteiro acima de zero.</summary>
    [Fact]
    public void Being_born_in_a_rich_house_still_shows_at_forty_over_all_the_villages()
    {
        const double t95 = 2.093;
        var cradle = Markets.Select(m => m.Mobility).ToList();
        Assert.Equal(20, cradle.Count);
        double mean = cradle.Average(), error = Math.Sqrt(cradle.Sum(v => (v - mean) * (v - mean)) / (cradle.Count - 1) / cradle.Count);
        Assert.True(mean - t95 * error > 0, $"média {mean:F3}, intervalo de 95% de {mean - t95 * error:F3} a {mean + t95 * error:F3}: {string.Join(" ", cradle.Select(v => v.ToString("F3")))}");
    }

    [Fact]
    public void The_coin_is_the_same_no_village_dies_and_most_forges_are_open_at_the_end()
    {
        foreach (var run in DefaultVillageCentury.Runs)
        {
            var all = run.Market!.Coin.Select(s => Total(s) + s.WrittenOff).ToList(); // o que saiu do mundo com registro conta
            Assert.True(all.Distinct().Count() == 1, $"seed {run.Seed}: {string.Join(" ", all)}");
            Assert.True(run.Alive[^1] > 0, $"seed {run.Seed} extinta");
        }
        Assert.True(Markets.Count(m => m.Coin[^1].ForgeAlive) > DefaultVillageCentury.Seeds / 2);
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
