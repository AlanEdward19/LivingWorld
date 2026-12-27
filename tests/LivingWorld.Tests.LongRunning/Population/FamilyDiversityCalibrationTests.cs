using System.Text.Json;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Population;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>FAM-32: faixa observada, controle negativo e piso empírico, ADR-0036.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class FamilyDiversityCalibrationTests
{
    public sealed record Sample(int Seed, double VitalityDifference, double OpennessDifference, double MinimumVitalityCv, int MinimumAlive, int FinalAlive);
    public sealed record Calibration(int Seeds, int GateYears, int CenturyYears, double ConfidenceZ, Sample[] Samples);
    private static string Root => FindRoot();
    private static string BaselinePath => Path.Combine(Root, "tests/baselines/family-diversity.json");

    /// <summary>Seeds do teste de 10 anos: as do século mais 80 só até o ano 10. Com 20, a diferença média balançava ±0,004 de uma versão
    /// do mundo para outra sem nada ter mudado, e a noite reprovava à toa (#583).</summary>
    public const int GateSeeds = 100;

    // O braço real dos 10 anos das primeiras seeds é o prefixo do século: sai da mesma corrida compartilhada (ADR-0044).
    private static readonly Lazy<Sample[]> Current = new(() => DefaultVillageCentury.Runs.Select(r => new Sample((int)r.Seed,
        r.GateVitalityDifference, r.GateOpennessDifference, DefaultVillageCentury.MinimumCv(r, 10), DefaultVillageCentury.MinimumAlive(r, 10), r.Alive[10])).Concat(Extra()).ToArray());
    private static readonly Lazy<Sample[]> Century = new(() => DefaultVillageCentury.Runs.Select(r => new Sample((int)r.Seed,
        r.CenturySelfDifference, r.CenturyOpennessSelfDifference, DefaultVillageCentury.MinimumCv(r, 100), DefaultVillageCentury.MinimumAlive(r, 100), r.Alive[100])).ToArray());

    private static string ExtraFile(string dir, int seed) => Path.Combine(dir, $"family-gate-seed-{seed:D3}.json");

    /// <summary>As seeds além das do século: lidas dos shards da noite, ou medidas aqui quando não há (<see cref="DefaultVillageCentury.RunsDir"/>).</summary>
    private static Sample[] Extra() => DefaultVillageCentury.ShardSpec is null && DefaultVillageCentury.RunsDir is { } dir
        ? Enumerable.Range(DefaultVillageCentury.Seeds + 1, GateSeeds - DefaultVillageCentury.Seeds)
            .Select(seed => JsonSerializer.Deserialize<Sample>(File.ReadAllText(ExtraFile(dir, seed)))!).ToArray()
        : Measure(10, GateSeeds - DefaultVillageCentury.Seeds, first: DefaultVillageCentury.Seeds + 1);

    /// <summary>A parte de um runner da noite: as seeds extras do shard, uma por arquivo, ao lado das corridas do século.</summary>
    internal static void WriteExtra(string shard, string dir) =>
        ParallelSeeds.ForEach(DefaultVillageCentury.SeedsOf(shard, DefaultVillageCentury.Seeds + 1, GateSeeds),
            seed => File.WriteAllText(ExtraFile(dir, (int)seed), JsonSerializer.Serialize(Measure(10, 1, first: (int)seed)[0])));

    /// <summary>Com <c>LW_RECORD_FAMILY_DIVERSITY=1</c> a baseline é regravada antes da primeira leitura, no mesmo processo
    /// que a verifica: o século compartilhado roda uma vez só para gravar e para conferir.</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Record_explicit_family_diversity_baseline() => Assert.Equal(GateSeeds, Baseline().Seeds);

    private static Calibration Record()
    {
        var samples = Current.Value;
        var century = Century.Value;
        samples = samples.Select((s, i) => i >= century.Length ? s : s with { MinimumVitalityCv = century[i].MinimumVitalityCv, MinimumAlive = century[i].MinimumAlive, FinalAlive = century[i].FinalAlive }).ToArray();
        Assert.All(samples, s => Assert.True(s.MinimumVitalityCv > 0 && s.MinimumAlive > 1, $"seed={s.Seed}: CV mínimo={s.MinimumVitalityCv}, população mínima={s.MinimumAlive}"));
        var recorded = new Calibration(GateSeeds, 10, 100, 2.5758293035489004, samples);
        File.WriteAllText(BaselinePath, JsonSerializer.Serialize(recorded, new JsonSerializerOptions { WriteIndented = true }));
        return recorded;
    }

    [Fact, Trait("Category", "Scenario")]
    public void Real_vitality_difference_stays_in_the_calibrated_band() => Assert.True(InBand(Current.Value.Select(s => s.VitalityDifference),
        Baseline().Samples.Select(s => s.VitalityDifference), out string detail), detail);

    [Fact, Trait("Category", "Scenario")]
    public void Unselected_trait_stays_in_the_neutral_band()
    {
        var differences = Current.Value.Select(s => s.OpennessDifference).ToArray();
        // Openness não entra na mortalidade nem na atração: a faixa calibrada é o controle.
        Assert.True(InBand(differences, Baseline().Samples.Select(s => s.OpennessDifference), out string detail), detail);
        // Sem seleção direta, o IC pareado admite zero. O AD-134 tirou esta exigência (−0,009, 2,8 EP, suspeita da saúde na
        // escolha de parceiro); o AD-163 (40 seeds: +0,005 ± 0,005; sem a saúde, igual) e o AD-164 (seeds 1–20, 10 anos:
        // −0,0098 ± 0,0067, 1,5 EP; sem a saúde −0,0074 ± 0,0057) mostraram que não se repete: a exigência volta.
        Assert.True(Math.Abs(differences.Average()) <= 1.959963984540054 * StandardError(differences),
            $"Controle negativo: diferença média {differences.Average()}, EP {StandardError(differences)}");
    }

    /// <summary>Classe própria: a seleção forte (20 seeds × 10 anos, pareada) roda em paralelo com o século em vez de esperar por ele.</summary>
    [Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
    public class StrongSelection
    {
        [Fact, Trait("Category", "Scenario")]
        public void Strong_selection_is_rejected_by_the_same_band()
        {
            var baseline = Baseline();
            var strong = Measure(baseline.GateYears, DefaultVillageCentury.Seeds, mortalityWeight: 20);
            Assert.False(InBand(strong.Select(s => s.VitalityDifference), baseline.Samples.Select(s => s.VitalityDifference), out string detail), detail);
            Assert.True(InBand(Current.Value.Select(s => s.VitalityDifference), baseline.Samples.Select(s => s.VitalityDifference), out detail), detail);
        }
    }

    [Fact, Trait("Category", "Scenario")]
    public void Vitality_does_not_collapse_at_century_checkpoints()
    {
        double floor = Baseline().Samples.Take(DefaultVillageCentury.Seeds).Min(s => s.MinimumVitalityCv);
        Assert.True(floor > 0, "Baseline não pode tornar o piso tautológico.");
        int populationFloor = Baseline().Samples.Take(DefaultVillageCentury.Seeds).Min(s => s.MinimumAlive);
        Assert.True(populationFloor > 1);
        Assert.All(Century.Value, s => Assert.True(s.MinimumVitalityCv >= floor && s.MinimumAlive >= populationFloor,
            $"seed={s.Seed}, mínimo CV={s.MinimumVitalityCv}, piso medido={floor}"));
    }

    [Fact]
    public void Baseline_contains_a_hundred_paired_seeds_and_a_positive_century_floor()
    {
        var baseline = Baseline();
        Assert.Equal(GateSeeds, baseline.Seeds);
        Assert.Equal(Enumerable.Range(1, baseline.Seeds), baseline.Samples.Select(s => s.Seed));
        Assert.Equal(10, baseline.GateYears);
        Assert.Equal(100, baseline.CenturyYears);
        Assert.All(baseline.Samples, s => Assert.True(s.MinimumVitalityCv > 0 && s.MinimumAlive > 1));
    }

    [Fact]
    public void Documented_criterion_names_the_executable_proofs()
    {
        string criterion = File.ReadAllText(Path.Combine(Root, "docs/roadmap/phase-07-family.md"));
        Assert.Contains("family-diversity.json", criterion);
        Assert.Contains("controle negativo", criterion);
        Assert.Contains("100 anos", criterion);
    }

    internal static void AssertVitalityBand() => new FamilyDiversityCalibrationTests().Real_vitality_difference_stays_in_the_calibrated_band();

    private static readonly Lazy<Calibration> Loaded = new(() => Environment.GetEnvironmentVariable("LW_RECORD_FAMILY_DIVERSITY") == "1"
        ? Record() : JsonSerializer.Deserialize<Calibration>(File.ReadAllText(BaselinePath))!);
    private static Calibration Baseline() => Loaded.Value;
    private static bool InBand(IEnumerable<double> actual, IEnumerable<double> reference, out string detail)
    {
        // As duas médias têm erro de sorteio, a gravada e a de agora: a margem conta os dois.
        double[] expected = reference.ToArray(), now = actual.ToArray();
        double mean = expected.Average(), observed = now.Average();
        double margin = Baseline().ConfidenceZ * Math.Sqrt(Math.Pow(StandardError(expected), 2) + Math.Pow(StandardError(now), 2));
        detail = $"CV real-neutro médio={observed}; baseline={mean}, margem IC99={margin}";
        return observed >= mean - margin && observed <= mean + margin;
    }
    private static double StandardError(double[] values) => Math.Sqrt(values.Sum(v => Math.Pow(v - values.Average(), 2)) / (values.Length - 1) / values.Length);
    private static double Cv(IEnumerable<double> values)
    {
        double[] all = values.ToArray();
        if (all.Length == 0 || all.Average() == 0) return 0;
        double mean = all.Average();
        return Math.Sqrt(all.Sum(v => Math.Pow(v - mean, 2)) / all.Length) / mean;
    }
    internal static Sample[] Measure(int years, int count, double? mortalityWeight = null, bool paired = true, int first = 1)
    {
        var samples = new Sample[count];
        ParallelSeeds.ForEach((ulong)first, (ulong)(first + count - 1), s =>
        {
            int seed = (int)s;
            var rules = ScenarioRunner.LateMarriageFamilyRules; // o mesmo mundo do século compartilhado
            if (mortalityWeight is { } weight) rules = rules with { VitalityMortalityWeight = weight };
            var (real, clock) = ScenarioRunner.Create((ulong)seed, familyRules: rules);
            var controlWorld = paired ? NeutralDriftScenarioHarness.Create((ulong)seed, true, rules: ScenarioRunner.LateMarriageFamilyRules) : default;
            double minimum = Cv(real.Npcs.Where(n => n.IsAlive).Select(n => n.Vitality));
            int minimumAlive = real.Npcs.Count(n => n.IsAlive);
            for (int year = 1; year <= years; year++)
            {
                clock.Run(real, real.Calendar.HoursPerYear);
                if (paired) controlWorld.Clock.Run(controlWorld.World, controlWorld.World.Calendar.HoursPerYear);
                minimum = Math.Min(minimum, Cv(real.Npcs.Where(n => n.IsAlive).Select(n => n.Vitality)));
                minimumAlive = Math.Min(minimumAlive, real.Npcs.Count(n => n.IsAlive));
            }
            var living = real.Npcs.Where(n => n.IsAlive).ToArray();
            var control = paired ? controlWorld.World.Npcs.Where(n => n.IsAlive).ToArray() : living;
            samples[seed - first] = new(seed,
                Cv(living.Select(n => n.Vitality)) - Cv(control.Select(n => n.Vitality)),
                Cv(living.Select(n => (double)n.Personality.Openness)) - Cv(control.Select(n => (double)n.Personality.Openness)), minimum, minimumAlive, living.Length);
        });
        return samples;
    }
    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root missing");
    }
}
