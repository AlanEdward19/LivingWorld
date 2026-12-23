using System.Text.Json.Nodes;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared;
using LivingWorld.Workers;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>Issue #143: a régua gravada em <c>tests/baselines/npc-liveliness.json</c> (20 seeds por cenário). Regravar é commit explícito:
/// <c>bash scripts/refresh-world-hashes.sh</c>.</summary>
internal static class LivelinessRuler
{
    public const string Village = "default.json", Reference = "test-civilization.json";

    public static readonly string Json = File.ReadAllText(Path.Combine(ObservatoryFixture.RepoRoot(), LivelinessBaseline.RelativePath));
    public static JsonNode Root => JsonNode.Parse(Json)!;
    public static int Years(string scenario) => Root["Scenarios"]![scenario]!["Years"]!.GetValue<int>();
    public static SortedDictionary<string, LivelinessBand> Bands(string scenario) => LivelinessBaseline.Read(Json, scenario)!;

    public static void AssertMatches(string scenario, string reportJson)
    {
        var actual = JsonNode.Parse(reportJson)!["summary"]!["individuals"]!.AsObject();
        var expected = Bands(scenario);
        Assert.Equal(expected.Keys, actual.Select(kv => kv.Key));
        foreach (var (name, band) in expected)
        {
            Assert.Equal(band.Median, actual[name]!["median"]!.GetValue<double>(), 9);
            Assert.Equal(band.Min, actual[name]!["min"]!.GetValue<double>(), 9);
            Assert.Equal(band.Max, actual[name]!["max"]!.GetValue<double>(), 9);
        }
    }
}

[Trait("Category", "Scenario")]
[Trait("Baseline", "World")]
public class LivelinessVillageBaselineTests
{
    [Fact]
    public void Twenty_seeds_of_the_default_village_match_the_recorded_liveliness()
    {
        var run = JsonNode.Parse(CivilizationDiversityBaselineTests.ReportJson.Value)!["summary"]!;
        Assert.Equal(LivelinessRuler.Root["Seeds"]!.GetValue<int>(), run["seeds"]!.GetValue<int>());
        Assert.Equal(LivelinessRuler.Years(LivelinessRuler.Village), run["years"]!.GetValue<int>());
        LivelinessRuler.AssertMatches(LivelinessRuler.Village, CivilizationDiversityBaselineTests.ReportJson.Value);
    }
}

[Trait("Category", "Scenario")]
[Trait("Baseline", "World")]
public class LivelinessReferenceBaselineTests
{
    [Fact]
    public void Twenty_seeds_of_the_reference_scenario_match_the_recorded_liveliness() =>
        LivelinessRuler.AssertMatches(LivelinessRuler.Reference, CivilizationReportCommand.BuildJson(
            Path.Combine(ObservatoryFixture.RepoRoot(), "scenarios", LivelinessRuler.Reference),
            LivelinessRuler.Root["FirstSeed"]!.GetValue<ulong>(), LivelinessRuler.Root["Seeds"]!.GetValue<int>(),
            LivelinessRuler.Years(LivelinessRuler.Reference)));
}

[Trait("Category", "Scenario")]
public class LivelinessProcessTests
{
    [Fact]
    public void The_same_seed_gives_the_same_numbers_in_two_processes()
    {
        string dir = Directory.CreateTempSubdirectory("liveliness").FullName;
        try
        {
            string scenario = CivilizationReportTests.ScenarioPath();
            string Report(string name)
            {
                string path = Path.Combine(dir, name);
                WorkersProcess.RunDigest($"civ-report \"{scenario}\" 1 1 1 \"{path}\"");
                return JsonNode.Parse(File.ReadAllText(path))!["seeds"]![0]!["individuals"]!.ToJsonString();
            }

            string first = Report("a.json");
            Assert.Contains("day_entropy", first);
            Assert.Equal(first, Report("b.json"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

/// <summary>Os pares de mutação da régua: rápidos (sem simular), rodam no gate.</summary>
public class LivelinessMutationTests
{
    public static TheoryData<string> Sentinels => new(LivelinessVerdict.Sentinels);

    [Theory]
    [MemberData(nameof(Sentinels))]
    public void An_idle_world_falls_below_the_band_and_a_random_world_rises_above_it(string metric)
    {
        double idle = SyntheticVillages.Idle()[metric], noise = SyntheticVillages.Noise()[metric];
        var village = LivelinessRuler.Bands(LivelinessRuler.Village)[metric];
        Assert.True(idle < village.Min, $"{metric}: o mundo ocioso ({idle}) cabe na faixa [{village.Min} a {village.Max}]");
        Assert.True(noise > village.Max, $"{metric}: o mundo de ruído ({noise}) cabe na faixa [{village.Min} a {village.Max}]");
        // O cenário de referência só serve de régua quando nenhuma semente perde a vila inteira (#141): mundo extinto é o próprio "mundo morto".
        if (LivelinessRuler.Bands(LivelinessRuler.Reference)["guard_population"].Min <= 0) return;
        var reference = LivelinessRuler.Bands(LivelinessRuler.Reference)[metric];
        Assert.True(idle < reference.Min && noise > reference.Max, $"{metric}: a faixa da referência [{reference.Min} a {reference.Max}] deixa passar {idle} ou {noise}");
    }

    private static Dictionary<string, double> Recorded(string metric, Func<LivelinessBand, double> value)
    {
        var bands = LivelinessRuler.Bands(LivelinessRuler.Village);
        var medians = bands.ToDictionary(kv => kv.Key, kv => kv.Value.Median);
        medians[metric] = value(bands[metric]);
        return medians;
    }

    [Fact]
    public void The_recorded_village_has_no_deviation_from_itself() => Assert.Empty(LivelinessVerdict.Compare(
        LivelinessRuler.Bands(LivelinessRuler.Village), LivelinessRuler.Bands(LivelinessRuler.Village).ToDictionary(kv => kv.Key, kv => kv.Value.Median)));

    [Theory]
    [InlineData("guard_population", -1)]
    [InlineData("guard_employment", -1)]
    [InlineData("guard_pantry_days", -1)]
    [InlineData("guard_hunger_deaths", 1)]
    [InlineData("guard_wakes_per_day", 1)]
    public void A_livelier_world_with_a_worse_village_is_reported(string guard, int side)
    {
        var finding = Assert.Single(LivelinessVerdict.Compare(
            LivelinessRuler.Bands(LivelinessRuler.Village), Recorded(guard, b => side < 0 ? b.Min - 1 : b.Max + 1)));
        Assert.Equal(guard, finding.Metric);
        Assert.Equal("a vila piorou", finding.Meaning);
    }

    [Theory]
    [MemberData(nameof(Sentinels))]
    public void Each_side_of_the_band_is_a_deviation_with_its_own_meaning(string metric)
    {
        var bands = LivelinessRuler.Bands(LivelinessRuler.Village);
        Assert.Equal((metric, "abaixo da faixa: vida de menos"), Named(LivelinessVerdict.Compare(bands, Recorded(metric, b => b.Min - 0.001))));
        Assert.Equal((metric, "acima da faixa: ruído"), Named(LivelinessVerdict.Compare(bands, Recorded(metric, b => b.Max + 0.001))));
        Assert.Empty(LivelinessVerdict.Compare(bands, Recorded(metric, b => b.Max)));
    }

    private static (string, string) Named(IReadOnlyList<LivelinessFinding> findings) => (Assert.Single(findings).Metric, findings[0].Meaning);

    [Fact]
    public void People_who_only_know_family_and_work_and_stand_idle_for_no_reason_are_reported()
    {
        var bands = LivelinessRuler.Bands(LivelinessRuler.Village);
        var medians = bands.ToDictionary(kv => kv.Key, kv => kv.Value.Median);
        (medians["bonds_outside"], medians["isolated"], medians["idle_unexplained"]) = (0, 1, 1);
        Assert.Equal(["bonds_outside", "isolated", "idle_unexplained"], LivelinessVerdict.Compare(bands, medians).Select(f => f.Metric));
    }

    [Theory]
    [InlineData(1, 20, 10, null)]
    [InlineData(2, 20, 10, "20 sementes a partir da 1")]
    [InlineData(1, 2, 10, "20 sementes a partir da 1")]
    [InlineData(1, 20, 2, "com 10 ano(s)")]
    public void Another_run_is_never_compared_with_the_recorded_band(int firstSeed, int seeds, int years, string? reason)
    {
        string? why = LivelinessBaseline.WhyNotComparable(LivelinessRuler.Json, LivelinessRuler.Village, (ulong)firstSeed, seeds, years);
        if (reason is null) { Assert.Null(why); return; }
        Assert.Contains(reason, why);
        var worse = new SortedDictionary<string, LivelinessBand>(StringComparer.Ordinal) { ["guard_population"] = new(0, 0, 0) };
        var lines = LivelinessBaseline.Describe(worse, LivelinessRuler.Bands(LivelinessRuler.Village), why).ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("DESVIO", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("sem comparação", StringComparison.Ordinal));
    }

    [Fact]
    public void A_band_recorded_with_an_extinct_seed_is_no_ruler()
    {
        var root = LivelinessRuler.Root;
        root["Scenarios"]![LivelinessRuler.Village]!["Metrics"]!["guard_population"]!["Min"] = 0.0;
        Assert.Contains("se extingue", LivelinessBaseline.WhyNotComparable(root.ToJsonString(), LivelinessRuler.Village, 1, 20, 10));
    }

    [Fact]
    public void The_command_prints_the_section_of_the_individuals()
    {
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            string output = WorkersProcess.RunDigest($"civ-report \"{CivilizationReportTests.ScenarioPath()}\" 1 1 1 \"{file}\"");
            Assert.Contains("indivíduos: mediana", output);
            Assert.Matches(@"(?m)^  day_entropy +\d", output);
            Assert.Contains("sem comparação", output); // uma semente de um ano não é a corrida gravada
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void The_command_line_section_names_each_metric_and_the_deviations()
    {
        var recorded = LivelinessRuler.Bands(LivelinessRuler.Village);
        var now = new SortedDictionary<string, LivelinessBand>(recorded, StringComparer.Ordinal) { ["day_entropy"] = new(0, 0, 0) };
        var lines = LivelinessBaseline.Describe(now, recorded).ToList();
        Assert.All(recorded.Keys, name => Assert.Contains(lines, l => l.TrimStart().StartsWith(name + " ", StringComparison.Ordinal)));
        Assert.StartsWith("DESVIO day_entropy", Assert.Single(lines, l => l.StartsWith("DESVIO", StringComparison.Ordinal)));
    }
}
