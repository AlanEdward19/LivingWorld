using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Baselines;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#990: quantos fatos de gente a história da vila padrão guarda, por tipo e por ano, com o limiar dos mundos do menu. Bicho e planta ficam de fora: têm conta
/// própria, e eram eles que a medida antiga contava. Mudar o peso de um tipo, o limiar ou de quem o fato fala muda a contagem.</summary>
public class PeopleFactsBaselineTests
{
    private const int Seeds = 20, Years = 2;
    private const double MenuThreshold = 0.4;
    private const string Name = "history-people";

    private static readonly Lazy<Dictionary<int, SortedDictionary<string, int>>> Measured = new(() => Measure(MenuThreshold, Seeds));

    /// <summary>"ano/tipo" → quantos.</summary>
    private static Dictionary<int, SortedDictionary<string, int>> Measure(double threshold, ulong seeds) =>
        ParallelSeeds.Map(1, seeds, seed =>
        {
            var (world, clock) = ScenarioRunner.Create(seed, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = threshold });
            clock.Run(world, Years * world.Calendar.HoursPerYear);
            var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var fact in world.Facts.Where(f => f.Beings is null && f.Participants.Count > 0))
            {
                string key = $"{fact.Tick / world.Calendar.HoursPerYear + 1}/{fact.Kind}";
                kinds[key] = kinds.GetValueOrDefault(key) + 1;
            }
            return (Seed: (int)seed, Kinds: kinds);
        }).ToDictionary(r => r.Seed, r => r.Kinds);

    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Baseline", "World")] // #583: conferido em todo PR (scripts/world-baselines.sh)
    public void Facts_about_people_are_the_recorded_ones_in_twenty_seeds()
    {
        Assert.All(Measured.Value, run => Assert.True(run.Value.Values.Sum() > 0, $"a semente {run.Key} não guardou nada de ninguém"));
        BaselineFixture.AssertMatches(BaselinesDir, Name, Measured.Value);
    }

    /// <summary>O par de mutação: subir o limiar tira da história o que pesa menos, e a referência reprova.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Another_threshold_is_caught_by_the_reference()
    {
        var raised = Measure(MenuThreshold + 0.05, 2);
        foreach (var (seed, kinds) in raised) Assert.NotEqual(Measured.Value[seed], kinds);
    }

    /// <summary>Regrava só com <c>LW_RECORD_HISTORY_PEOPLE=1</c> (<c>scripts/refresh-world-hashes.sh</c>).</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Record_history_people_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_HISTORY_PEOPLE") == "1") BaselineFixture.Record(BaselinesDir, Name, Measured.Value);
    }

    private static readonly string BaselinesDir = Path.Combine(RepoRoot(), "tests", "baselines");

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
