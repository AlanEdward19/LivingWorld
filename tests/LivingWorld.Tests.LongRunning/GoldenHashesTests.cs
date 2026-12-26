using System.Text.Json;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning;

/// <summary>Task 9: tests/golden/world-hashes.json versiona {cenário, seed, ticks, hash}.
/// Mudança legítima de regra quebra o arquivo; atualizar o baseline vira commit explícito,
/// nunca efeito colateral do gate. Gate padrão só cobre o entry barato (100 ticks);
/// horizontes longos ficam em <c>Category=Scenario</c>.</summary>
public class GoldenHashesTests
{
    public sealed record GoldenEntry(string Scenario, ulong Seed, long Ticks, string CanonicalHash);

    private static readonly string GoldenPath = Path.Combine(FindRepoRoot(), "tests", "golden", "world-hashes.json");

    private static List<GoldenEntry> AllEntries() =>
        JsonSerializer.Deserialize<List<GoldenEntry>>(File.ReadAllText(GoldenPath))!;

    public static IEnumerable<object[]> GateEntries() =>
        AllEntries().Where(e => e.Ticks <= 100).Select(e => new object[] { e });

    public static IEnumerable<object[]> ScenarioEntries() =>
        AllEntries().Where(e => e.Ticks > 100).Select(e => new object[] { e });

    [Fact(Skip = "Regravar: dotnet test --filter ZZZ_record_golden_hashes")]
    public void ZZZ_record_golden_hashes()
    {
        var entries = new List<GoldenEntry>
        {
            new("default", 42, 3650, ScenarioRunner.RunAndHash(42, 3650).Item1),
            new("default", 43, 3650, ScenarioRunner.RunAndHash(43, 3650).Item1),
            new("default", 42, 100, ScenarioRunner.RunAndHash(42, 100).Item1),
            new("default", 42, 17280, ScenarioRunner.RunAndHash(42, 17280).Item1), // 2 anos
            // #166: sem doença nova o mundo é o de antes: gravado com o hash que a main tinha no default
            new(ScenarioRunner.DiseaseEvolutionOff, 42, 3650, ScenarioRunner.RunAndHash(42, 3650, ScenarioRunner.DiseaseEvolutionOff).Item1),
            new(ScenarioRunner.DiseaseEvolutionOff, 42, 17280, ScenarioRunner.RunAndHash(42, 17280, ScenarioRunner.DiseaseEvolutionOff).Item1),
            // #161: com as regras dela desligadas o mundo é o de antes: gravado com o hash que a main tinha no default
            new(ScenarioRunner.ReproductionExtrasOff, 42, 3650, ScenarioRunner.RunAndHash(42, 3650, ScenarioRunner.ReproductionExtrasOff).Item1),
            new(ScenarioRunner.ReproductionExtrasOff, 42, 17280, ScenarioRunner.RunAndHash(42, 17280, ScenarioRunner.ReproductionExtrasOff).Item1),
            // #151: com a regra dela desligada o mundo é o de antes: gravado com o hash que a main tinha no default
            new(ScenarioRunner.HouseholdCareOff, 42, 3650, ScenarioRunner.RunAndHash(42, 3650, ScenarioRunner.HouseholdCareOff).Item1),
            new(ScenarioRunner.HouseholdCareOff, 42, 17280, ScenarioRunner.RunAndHash(42, 17280, ScenarioRunner.HouseholdCareOff).Item1),
        };
        File.WriteAllText(GoldenPath, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Theory]
    [MemberData(nameof(GateEntries))]
    [Trait("Baseline", "World")] // #583: conferido em todo PR (scripts/world-baselines.sh)
    public void Gate_scenario_hash_matches_committed_golden_file(GoldenEntry entry)
    {
        AssertHashMatches(entry);
    }

    [Theory]
    [MemberData(nameof(ScenarioEntries))]
    [Trait("Category", "Scenario")]
    [Trait("Baseline", "World")] // #583: conferido em todo PR (scripts/world-baselines.sh)
    public void Long_horizon_scenario_hash_matches_committed_golden_file(GoldenEntry entry)
    {
        AssertHashMatches(entry);
    }

    public sealed record RuleOffEntry(string Without, ulong Seed, long Ticks, string CanonicalHash);

    public static IEnumerable<object[]> RuleOffEntries() =>
        JsonSerializer.Deserialize<List<RuleOffEntry>>(File.ReadAllText(Path.Combine(FindRepoRoot(), "tests", "golden", "rule-off-hashes.json")))!
            .Select(e => new object[] { e });

    /// <summary>#192, #173 e #201: desligada, a regra opcional não deixa rastro. Os hashes de cada uma entraram copiados do
    /// <c>world-hashes.json</c> anterior a ela, não gerados com ela.</summary>
    [Theory]
    [MemberData(nameof(RuleOffEntries))]
    [Trait("Baseline", "World")]
    public void With_the_rule_off_the_world_is_the_one_from_before_the_rule(RuleOffEntry entry) =>
        Assert.Equal(entry.CanonicalHash, ScenarioRunner.RunAndHash(entry.Seed, entry.Ticks, entry.Without).CanonicalHash);

    private static void AssertHashMatches(GoldenEntry entry)
    {
        var (canonical, _) = ScenarioRunner.RunAndHash(entry.Seed, entry.Ticks, entry.Scenario);

        Assert.Equal(entry.CanonicalHash, canonical);
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado a partir de " + AppContext.BaseDirectory);
    }
}
