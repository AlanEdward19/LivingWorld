using System.Text.Json;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.LongRunning.Population;

namespace LivingWorld.Tests.LongRunning.Economy;

/// <summary>#168: onde a moeda fica por 100 anos na vila padrão (20 seeds, a corrida compartilhada do século). A parte de cada lugar e o
/// Gini dos adultos ficam, década a década, na faixa gravada em <c>tests/baselines/coin-distribution.json</c> (o menor e o maior valor das
/// 20 seeds com a #168, a #170 e a #171 ligadas): as dez seeds do meio têm de caber nela, porque uma ou outra seed na ponta é acaso; a soma não muda, nenhuma vila some e a ferraria vende às casas.</summary>
[Trait("Category", "Century")]
[Trait("Category", "Scenario")]
public class CoinDistributionTests
{
    private const int Needed = 18; // de 20 seeds
    private static readonly string BaselinePath = Path.Combine(RepoRoot(), "tests", "baselines", "coin-distribution.json");

    private static readonly (string Name, Func<EconomyTally.Sample, double> Of)[] Fields =
    [
        ("carteiras", s => Share(s, s.Wallets)), ("fazenda", s => Share(s, s.Farm)), ("ferraria", s => Share(s, s.Forge)),
        ("cidade", s => Share(s, s.Cities)), ("gini", s => s.GiniAdults),
    ];

    private static long Total(EconomyTally.Sample s) => s.Wallets + s.Farm + s.Forge + s.Other + s.Cities;
    private static double Share(EconomyTally.Sample s, long part) => 100.0 * part / Total(s);

    [Fact]
    public void Coin_stays_within_the_recorded_band_of_every_decade()
    {
        var bands = JsonSerializer.Deserialize<Dictionary<string, double[][]>>(File.ReadAllText(BaselinePath))!;
        // uma amostra por década, na ordem: com a década repetida, o ano 30 era julgado pela faixa do ano 60 (#583)
        Assert.All(DefaultVillageCentury.Runs, r => Assert.Equal(bands["gini"].Select((_, d) => d * 10), r.Coin.Select(s => s.Year)));
        var outside = new List<string>();
        foreach (var (name, of) in Fields)
            for (int d = 1; d < bands[name].Length; d++) // o ano 0 é o declarado, igual em toda seed
            {
                var band = bands[name][d];
                var values = DefaultVillageCentury.Runs.Select(r => of(r.Coin[d])).ToList();
                values.Sort();
                double low = values[values.Count / 4], high = values[values.Count - 1 - values.Count / 4];
                if (low < band[0] || high > band[1]) outside.Add($"{name} ano {d * 10}: [{low:F3}; {high:F3}] fora de [{band[0]:F3}; {band[1]:F3}]");
            }
        Assert.True(outside.Count == 0, string.Join("\n", outside));
    }

    [Fact]
    public void The_sum_never_changes_no_village_dies_and_the_forge_sells_to_houses()
    {
        foreach (var run in DefaultVillageCentury.Runs)
        {
            var all = run.Coin.Select(s => Total(s) + s.WrittenOff).ToList(); // o que saiu do mundo com registro conta
            Assert.True(all.Distinct().Count() == 1, $"seed {run.Seed}: {string.Join(" ", all)}");
            Assert.True(run.Alive[^1] > 0, $"seed {run.Seed} extinta");
        }
        Assert.True(DefaultVillageCentury.Runs.Count(r => r.HomeWaresUnits > 0) >= Needed);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir.FullName;
    }
}
