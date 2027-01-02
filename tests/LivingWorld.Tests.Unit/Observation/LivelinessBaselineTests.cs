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

        var seeds = JsonNode.Parse(reportJson)!["seeds"]!.AsArray();
        foreach (var (name, _, _) in LivelinessVerdict.OneSided) // o valor de cada semente também é o de hoje
            Assert.Equal(seeds.Select(s => Math.Round(s!["individuals"]![name]!.GetValue<double>(), 9)), expected[name].BySeed!.Select(v => Math.Round(v!.Value, 9)));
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
    /// <summary>Escritas à mão, e não lidas do código: quem tirar uma métrica do alarme ou inverter o lado ruim dela reprova aqui.</summary>
    private static readonly string[] BothSides =
    [
        "time_evenness", "day_entropy", "day_distance_1", "day_distance_7", "peer_distance", "sync_peak", "bonds", "motive_evenness",
        "life_events", "life_diversity",
    ];

    public static TheoryData<string> Sentinels => new(BothSides);

    [Theory]
    [MemberData(nameof(Sentinels))]
    public void An_idle_world_falls_below_the_band_and_a_random_world_rises_above_it(string metric)
    {
        double idle = SyntheticVillages.Idle()[metric], noise = SyntheticVillages.Noise()[metric];
        var village = LivelinessRuler.Bands(LivelinessRuler.Village)[metric];
        Assert.True(idle < village.Min, $"{metric}: o mundo ocioso ({idle}) cabe na faixa [{village.Min} a {village.Max}]");
        Assert.True(noise > village.Max, $"{metric}: o mundo de ruído ({noise}) cabe na faixa [{village.Min} a {village.Max}]");
        Assert.True(LivelinessRuler.Bands(LivelinessRuler.Reference)["guard_population"].Min > 0, "a referência só serve de régua se nenhuma semente perde a vila (#141)");
        var reference = LivelinessRuler.Bands(LivelinessRuler.Reference)[metric];
        Assert.True(idle < reference.Min && noise > reference.Max, $"{metric}: a faixa da referência [{reference.Min} a {reference.Max}] deixa passar {idle} ou {noise}");
    }

    private static SortedDictionary<string, LivelinessBand> Village => LivelinessRuler.Bands(LivelinessRuler.Village);

    /// <summary>A vila gravada, com a mediana de uma métrica trocada e sem os valores por semente dela.</summary>
    private static SortedDictionary<string, LivelinessBand> Recorded(string metric, Func<LivelinessBand, double> value)
    {
        var bands = Village;
        bands[metric] = bands[metric] with { Median = value(bands[metric]), BySeed = null };
        return bands;
    }

    /// <summary>A vila gravada, com uma métrica trocada semente a semente.</summary>
    private static SortedDictionary<string, LivelinessBand> Reseeded(string metric, Func<double, int, double> value)
    {
        var bands = Village;
        bands[metric] = LivelinessBand.Of(bands[metric].BySeed!.Select((v, i) => (double?)value(v!.Value, i)).ToList());
        return bands;
    }

    [Fact]
    public void The_recorded_village_has_no_deviation_from_itself() => Assert.Empty(LivelinessVerdict.Compare(Village, Village));

    /// <summary>A métrica, se o ruim é subir, e o que o alarme diz. Também escritas à mão.</summary>
    private static readonly (string Metric, bool Rises, string Meaning)[] BadSide =
    [
        ("bonds_outside", false, "vida de menos"), ("isolated", true, "vida de menos"), ("idle_unexplained", true, "vida de menos"),
        ("guard_population", false, "a vila piorou"), ("guard_employment", false, "a vila piorou"), ("guard_pantry_days", false, "a vila piorou"),
        ("guard_hunger_deaths", true, "a vila piorou"), ("guard_wakes_per_day", true, "a vila piorou"),
    ];

    public static TheoryData<string, bool, string> OneSided
    {
        get
        {
            var data = new TheoryData<string, bool, string>();
            foreach (var (metric, rises, meaning) in BadSide) data.Add(metric, rises, meaning);
            return data;
        }
    }

    [Fact]
    public void Every_metric_that_gives_the_alarm_has_its_case_here()
    {
        Assert.Equal(BothSides, LivelinessVerdict.Sentinels);
        Assert.Equal(BadSide, LivelinessVerdict.OneSided);
    }

    [Theory]
    [MemberData(nameof(OneSided))]
    public void A_livelier_world_with_a_worse_village_is_reported(string metric, bool rises, string meaning)
    {
        var finding = Assert.Single(LivelinessVerdict.Compare(Village, Recorded(metric, b => rises ? b.Max + 1 : b.Min - 1)));
        Assert.Equal((metric, $"fora da faixa: {meaning}"), (finding.Metric, finding.Meaning));
        Assert.Empty(LivelinessVerdict.Compare(Village, Recorded(metric, b => rises ? b.Min - 1 : b.Max + 1))); // melhorar não é desvio
    }

    /// <summary>A faixa é larga: cada métrica piora um pouco em 18 sementes, a mediana continua dentro dela, e mesmo assim é desvio.</summary>
    [Theory]
    [MemberData(nameof(OneSided))]
    public void A_small_loss_in_almost_every_seed_is_reported_even_inside_the_band(string metric, bool rises, string meaning)
    {
        double step = rises ? 1e-6 : -1e-6;
        var now = Reseeded(metric, (v, i) => i < 18 ? v + step : v);
        var before = Village;
        before[metric] = before[metric] with { Min = before[metric].Min - 1, Max = before[metric].Max + 1 }; // só o par pode acusar
        Assert.Equal($"pior em 18 de 20 sementes: {meaning}", Assert.Single(LivelinessVerdict.Compare(before, now)).Meaning);
        Assert.Empty(LivelinessVerdict.Compare(before, Reseeded(metric, (v, i) => i < 17 ? v + step : v)));
        Assert.Empty(LivelinessVerdict.Compare(before, Reseeded(metric, (v, _) => v - step)));
    }

    /// <summary>Os dois casos que passavam: população 22 para 17 e emprego 1,00 para 0,82. O emprego 5% menor também é acusado, e a despensa 5% menor, que cabe na faixa entre sementes.</summary>
    [Fact]
    public void A_village_with_five_people_less_or_a_fifth_less_jobs_does_not_pass()
    {
        var smaller = Reseeded("guard_population", (v, _) => v - 5);
        var jobless = Reseeded("guard_employment", (v, _) => v * 0.82);
        Assert.InRange(smaller["guard_population"].Median, Village["guard_population"].Min, Village["guard_population"].Max);
        var fewerJobs = Reseeded("guard_employment", (v, _) => v * 0.95);
        var wide = Village; // a vila gravada pode ter emprego pleno em todas as sementes: a faixa larga é posta aqui, e só o par pode acusar
        wide["guard_employment"] = wide["guard_employment"] with { Min = Math.Min(wide["guard_employment"].Min, 0.9) };
        Assert.InRange(fewerJobs["guard_employment"].Median, wide["guard_employment"].Min, wide["guard_employment"].Max);
        var leaner = Reseeded("guard_pantry_days", (v, _) => v * 0.95); // dentro da faixa entre sementes, e também acusado (o emprego hoje é 1,00 em todas: não tem faixa)
        Assert.InRange(leaner["guard_pantry_days"].Median, Village["guard_pantry_days"].Min, Village["guard_pantry_days"].Max);
        Assert.Equal("guard_pantry_days", Assert.Single(LivelinessVerdict.Compare(Village, leaner)).Metric);
        Assert.Equal("guard_population", Assert.Single(LivelinessVerdict.Compare(Village, smaller)).Metric);
        Assert.Equal("guard_employment", Assert.Single(LivelinessVerdict.Compare(Village, jobless)).Metric);
        Assert.Equal("guard_employment", Assert.Single(LivelinessVerdict.Compare(Village, fewerJobs)).Metric);
        Assert.Equal("guard_employment", Assert.Single(LivelinessVerdict.Compare(wide, fewerJobs)).Metric);
    }

    [Fact]
    public void One_extinct_seed_and_a_metric_that_vanished_are_reported()
    {
        Assert.Contains("se extinguiu", Assert.Single(LivelinessVerdict.Compare(Village, Reseeded("guard_population", (v, i) => i == 0 ? 0 : v))).Meaning);
        var now = Village;
        now.Remove("isolated");
        Assert.Contains("sumiu", Assert.Single(LivelinessVerdict.Compare(Village, now)).Meaning);
    }

    [Theory]
    [MemberData(nameof(Sentinels))]
    public void Each_side_of_the_band_is_a_deviation_with_its_own_meaning(string metric)
    {
        Assert.Equal((metric, "abaixo da faixa: vida de menos"), Named(LivelinessVerdict.Compare(Village, Recorded(metric, b => b.Min - 0.001))));
        Assert.Equal((metric, "acima da faixa: ruído"), Named(LivelinessVerdict.Compare(Village, Recorded(metric, b => b.Max + 0.001))));
        Assert.Empty(LivelinessVerdict.Compare(Village, Recorded(metric, b => b.Max)));
    }

    private static (string, string) Named(IReadOnlyList<LivelinessFinding> findings) => (Assert.Single(findings).Metric, findings[0].Meaning);

    /// <summary>Par de mutação dos sinais de mundo morto com um lado só: o mundo ocioso acusa os três, e o de ruído nenhum.</summary>
    [Fact]
    public void People_who_only_know_family_and_work_and_stand_idle_for_no_reason_are_reported()
    {
        string[] signs = ["bonds_outside", "isolated", "idle_unexplained"];
        IEnumerable<string> Reported(IReadOnlyDictionary<string, double> world)
        {
            var now = Village;
            foreach (string sign in signs) now[sign] = new(world[sign], world[sign], world[sign]);
            return LivelinessVerdict.Compare(Village, now).Select(f => f.Metric);
        }

        Assert.Equal(signs, Reported(SyntheticVillages.Idle()));
        Assert.Empty(Reported(SyntheticVillages.Noise()));
    }

    /// <summary>Um relatório com os números gravados da vila e do cenário de referência; <paramref name="village"/> troca os da vila.</summary>
    private static string[] Reports(Func<string, double, double>? village = null)
    {
        var root = LivelinessRuler.Root;
        return [.. root["Scenarios"]!.AsObject().Select(kv =>
        {
            var metrics = kv.Value!["Metrics"]!.AsObject();
            var seeds = Enumerable.Range(0, root["Seeds"]!.GetValue<int>()).Select(i => (JsonNode)new JsonObject
            {
                ["seed"] = root["FirstSeed"]!.GetValue<int>() + i,
                ["individuals"] = new JsonObject(metrics.Select(m =>
                {
                    double value = (m.Value!["BySeed"]?[i] ?? m.Value["Median"])!.GetValue<double>();
                    return KeyValuePair.Create(m.Key, (JsonNode?)(kv.Key == LivelinessRuler.Village && village is not null ? village(m.Key, value) : value));
                })),
            });
            return new JsonObject
            {
                ["scenario"] = kv.Key, ["seeds"] = new JsonArray([.. seeds]), ["summary"] = new JsonObject { ["years"] = kv.Value["Years"]!.GetValue<int>() },
            }.ToJsonString();
        })];
    }

    /// <summary>Quem piora o mundo não apaga a própria prova: sem motivo nada é regravado, e o motivo aceito fica no arquivo.</summary>
    [Fact]
    public void Recording_over_a_worse_village_needs_a_reason_that_stays_in_the_file()
    {
        var worse = Reports((metric, value) => metric == "guard_population" ? value - 5 : value);

        var refused = LivelinessBaseline.Record(LivelinessRuler.Json, worse, reason: " ");
        Assert.Null(refused.Json);
        Assert.Contains(refused.Lines, l => l.StartsWith($"{LivelinessRuler.Village}: DESVIO guard_population", StringComparison.Ordinal));

        string accepted = LivelinessBaseline.Record(LivelinessRuler.Json, worse, "menos casas de propósito").Json!;
        Assert.Equal(LivelinessRuler.Bands(LivelinessRuler.Village)["guard_population"].Median - 5, LivelinessBaseline.Read(accepted, LivelinessRuler.Village)!["guard_population"].Median);
        var last = JsonNode.Parse(accepted)!["Scenarios"]![LivelinessRuler.Village]!["LastAccepted"]!;
        Assert.Equal("menos casas de propósito", last["Reason"]!.GetValue<string>());
        Assert.Contains("guard_population", Assert.Single(last["Deviations"]!.AsArray())!.GetValue<string>());
        Assert.NotNull(LivelinessBaseline.Record(accepted, worse, null).Json); // a régua nova é a que vale
    }

    /// <summary>O comando que o <c>refresh-world-hashes.sh</c> chama: "-" quer dizer sem motivo, e a recusa sai 3 sem tocar no arquivo.</summary>
    [Fact]
    public void The_recording_command_refuses_with_its_own_exit_code_and_leaves_the_file_alone()
    {
        string dir = Directory.CreateTempSubdirectory("regua").FullName;
        try
        {
            string ruler = Path.Combine(dir, "regua.json");
            File.WriteAllText(ruler, LivelinessRuler.Json);
            var worse = Reports((metric, value) => metric == "guard_hunger_deaths" ? value + 3 : value).Select((json, i) =>
            {
                string path = Path.Combine(dir, $"{i}.json");
                File.WriteAllText(path, json);
                return path;
            }).ToList();

            Assert.Equal(3, CivilizationReportCommand.RecordLiveliness("-", worse, ruler));
            Assert.Equal(LivelinessRuler.Json, File.ReadAllText(ruler));
            Assert.Equal(0, CivilizationReportCommand.RecordLiveliness("seca de propósito", worse, ruler));
            Assert.Contains("seca de propósito", File.ReadAllText(ruler));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Recording_the_same_world_needs_no_reason_and_another_run_is_refused()
    {
        var same = LivelinessBaseline.Record(LivelinessRuler.Json, Reports(), null);
        Assert.Equal(Village["isolated"].BySeed, LivelinessBaseline.Read(same.Json!, LivelinessRuler.Village)!["isolated"].BySeed);
        Assert.Throws<ArgumentException>(() => LivelinessBaseline.Record(LivelinessRuler.Json, Reports().Take(1), null)); // falta um cenário
        Assert.Throws<ArgumentException>(() => LivelinessBaseline.Record(
            LivelinessRuler.Json, Reports().Select(r => r.Replace("\"seed\":1,", "\"seed\":7,", StringComparison.Ordinal)), null));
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
