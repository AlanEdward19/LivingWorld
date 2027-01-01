using System.Text.Json;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1546. A seleção só vê os mundos de treino. O resultado é um bloco Rules.Brain para outro cenário.</summary>
public class BrainEvolutionReport
{
    private sealed record Genome(double LearningPerPoint, int MeanWindow, double RearingPullPerSample, double AdultLearningFloor, bool AdaptiveExpectations)
    {
        internal static Genome From(BrainRules r) =>
            new(r.LearningPerPoint, r.MeanWindow, r.RearingPullPerSample, r.AdultLearningFloor, r.AdaptiveExpectations);

        internal BrainRules Rules()
        {
            var parsed = ScenarioWorldRules.ReadBrain(JsonSerializer.SerializeToNode(this)!.AsObject());
            if (!parsed.IsSuccess) throw new InvalidOperationException(parsed.Error);
            var valid = BrainRules.Validate(parsed.Value!);
            return valid.Value ?? throw new InvalidOperationException(valid.Error);
        }

        internal Genome Cross(Genome other, WorldRng rng, int radius = 1)
        {
            double Gene(double a, double b, double step, double min, double max)
            {
                double parent = rng.NextDouble() < 0.5 ? a : b;
                int direction = (int)(3 * rng.NextDouble()) - 1;
                return Math.Round(Math.Clamp(parent + direction * step * radius, min, max), 4);
            }

            return new(Gene(LearningPerPoint, other.LearningPerPoint, 0.02, 0.01, 0.2),
                (int)Gene(MeanWindow, other.MeanWindow, 8, 8, 96),
                Gene(RearingPullPerSample, other.RearingPullPerSample, 0.01, 0, 0.1),
                Gene(AdultLearningFloor, other.AdultLearningFloor, 0.1, 0.05, 1),
                (rng.NextDouble() < 0.5 ? AdaptiveExpectations : other.AdaptiveExpectations) ^ (rng.NextDouble() < 0.2));
        }
    }

    private sealed record Outcome(ulong Seed, long Score, int Survivors, long Samples, double Error,
        int Learned, int SkillGrowth, int CityDelta, long Inventions, long Lessons);

    // Coorte fixa: morrer não melhora a média de quem sobrou. Nenhum nome de ação entra na seleção.
    private static Outcome RunVillage(BrainRules rules, ulong seed, int days)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        world.UseBrain(rules);
        world.ForecastProbe = new WorldState.ForecastErrors();
        int cities = world.Cities.Count;
        var cohort = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToArray();
        var skill = cohort.Select(n => n.Skills.Best()).ToArray();
        long sum = 0;
        for (int day = 0; day < days; day++)
        {
            clock.Run(world, world.Calendar.HoursPerDay);
            long tick = world.CurrentDate.TotalHours;
            foreach (var n in cohort)
            {
                if (!n.IsAlive) continue;
                double mood = n.Psyche is null ? 0 : PsycheMechanic.AffectOf(world, n, tick).Valence;
                sum += n.HungerAt(tick) + n.ThirstAt(tick) + n.SleepAt(tick) + n.SocialAt(tick)
                    + 100 + (long)Math.Round(100 * Math.Clamp(mood, -1, 1));
            }
        }

        return new Outcome(seed, sum, cohort.Count(n => n.IsAlive), world.ForecastProbe.Samples, world.ForecastProbe.Total,
            cohort.Count(n => n.Brain is { } brain && brain.Gains.Any(g => g != 0)),
            cohort.Where((n, index) => n.Skills.Best() > skill[index]).Count(), world.Cities.Count - cities,
            world.InventionTally.Inventions, clock.Systems.OfType<SkillTeachingSystem>().Single().FamilyLessons);
    }

    private static Outcome[] Batch(Genome genome, ulong first, int count, int days, bool family = false)
    {
        var rules = genome.Rules() with { LearnFromCaregivers = family };
        return ParallelSeeds.Map(first, first + (ulong)count - 1, seed => RunVillage(rules, seed, days));
    }

    private static Genome Evolve(Genome start, int generations, WorldRng rng, Func<Genome, long> evaluate, List<long>? curve = null, Genome? challenger = null)
    {
        var scores = new Dictionary<Genome, long>();
        long Fitness(Genome g)
        {
            if (!scores.TryGetValue(g, out long score)) scores[g] = score = evaluate(g);
            return score;
        }

        curve?.Add(Fitness(start));
        Genome first = start, second = challenger ?? start;
        int stagnant = 0;
        for (int i = 0; i < generations; i++)
        {
            // Duas buscas locais e uma mais ampla a cada três rodadas sem progresso.
            int radius = Math.Min(4, 1 + stagnant / 3);
            Genome[] candidates = [first, second, first.Cross(second, rng), first.Cross(second, rng), first.Cross(second, rng, radius)];
            // Ordem estável: em empate prevalece a base. Evita duplicar o campeão entre os pais.
            var ranked = candidates.Distinct().OrderByDescending(Fitness).ToArray();
            stagnant = Fitness(ranked[0]) > Fitness(first) ? 0 : stagnant + 1;
            first = ranked[0];
            curve?.Add(Fitness(first));
            second = ranked.Length > 1 ? ranked[1] : first;
        }

        return first;
    }

    [Fact]
    public void Selection_retains_the_best_and_replays_the_same_valid_scenario()
    {
        var start = Genome.From(BrainRules.Default);
        Genome Run() => Evolve(start, 6, new WorldRng(42), g => g.MeanWindow);
        var winner = Run();
        Assert.True(winner.MeanWindow > start.MeanWindow);
        Assert.Equal(winner, Run());
        Assert.Equal(winner, Genome.From(winner.Rules()));
        Assert.Equal(start, Evolve(start, 4, new WorldRng(42), _ => 0));
    }

    private static bool Improves(long baseline, long selected, long control, long validation) =>
        selected > baseline && validation > control;

    [Theory]
    [InlineData(11, 21, true)]
    [InlineData(10, 21, false)]
    [InlineData(9, 21, false)]
    [InlineData(11, 20, false)]
    [InlineData(11, 19, false)]
    public void Export_requires_strict_improvement_in_both_samples(long selected, long validation, bool promote)
    {
        Assert.Equal(promote, Improves(10, selected, 20, validation));
    }

    private static bool Generalizes(Outcome[] candidate, Outcome[] reference)
    {
        int wins = 0;
        for (int i = 0; i < reference.Length; i++)
        {
            var (a, b) = (candidate[i], reference[i]);
            if (a.Seed != b.Seed || a.Survivors < b.Survivors || a.Samples == 0 || b.Samples == 0) return false;
            if (a.Score > b.Score) wins++;
        }

        return wins > reference.Length / 2
            && candidate.Sum(r => r.Error) / candidate.Sum(r => r.Samples) <= reference.Sum(r => r.Error) / reference.Sum(r => r.Samples);
    }

    [Fact]
    public void A_single_lucky_village_deaths_or_worse_forecasts_block_promotion()
    {
        var a = new Outcome(1, 10, 3, 5, 15, 0, 0, 0, 0, 0);
        var b = a with { Seed = 2 };
        var better = a with { Score = 12 };
        var other = better with { Seed = 2 };
        Assert.True(Generalizes([better, other], [a, b]));
        Assert.False(Generalizes([better, b], [a, b]));
        Assert.False(Generalizes([better, other with { Survivors = 2 }], [a, b]));
        Assert.False(Generalizes([better, other with { Error = 16 }], [a, b]));
        Assert.False(Generalizes([other, better], [a, b]));
    }

    // Só os parâmetros aprovados do relatório anterior entram na seleção, nunca as memórias dos NPCs.
    private static Genome Previous(string json, ulong first, int count)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        ulong oldFirst = root.GetProperty("first").GetUInt64();
        int oldCount = root.GetProperty("count").GetInt32();
        if (oldFirst is 0 or > 9999 || oldCount is < 1 or > 128 ||
            (first < oldFirst + (ulong)(2 * oldCount) && oldFirst < first + (ulong)(2 * count)))
            throw new ArgumentException("Escolha sementes novas, sem sobreposição com o relatório anterior.");
        var g = root.GetProperty("Rules").GetProperty("Brain").Deserialize<Genome>();
        if (g is not
            {
                LearningPerPoint: >= 0.01 and <= 0.2, MeanWindow: >= 8 and <= 96,
                RearingPullPerSample: >= 0 and <= 0.1, AdultLearningFloor: >= 0.05 and <= 1
            })
            throw new ArgumentException("Parâmetros fora da faixa do treino.");
        return g;
    }

    [Fact]
    public void A_previous_winner_must_compete_on_fresh_seeds_and_can_lose()
    {
        var start = Genome.From(BrainRules.Default);
        var prior = start with { MeanWindow = 8 };
        var json = JsonSerializer.Serialize(new { first = 11, count = 5, Rules = new { Brain = prior } });
        Assert.Throws<ArgumentException>(() => Previous(json, 20, 2));
        Assert.Equal(prior, Previous(json, 21, 2));
        Assert.Equal(start, Evolve(start, 1, new WorldRng(42), g => g == start ? 1 : 0, challenger: prior));
        Assert.Equal(prior, Evolve(start, 1, new WorldRng(42), g => g == prior ? 1 : 0, challenger: prior));
    }

    [Fact]
    [Trait("Category", "Report")]
    public void Train()
    {
        if (Environment.GetEnvironmentVariable("LW_EVOLVE_OUT") is not { Length: > 0 } output) return;
        int days = int.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_DAYS")!);
        int generations = int.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_GENERATIONS")!);
        var start = Genome.From(BrainRules.Default);
        int count = int.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_SEEDS")!);
        ulong first = ulong.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_FIRST")!);
        ulong heldOut = first + (ulong)count;
        List<long> curve = [];
        int evaluated = 0;
        long Training(Genome g)
        {
            evaluated++;
            return Batch(g, first, count, days).Sum(row => row.Score);
        }

        var prior = Environment.GetEnvironmentVariable("LW_EVOLVE_FROM") is { Length: > 0 } file
            ? Previous(File.ReadAllText(file), first, count) : null;
        var winner = Evolve(start, generations, new WorldRng(first).Derive(1546), Training, curve, prior);
        long baseline = curve[0], selected = curve[^1];
        Assert.True(selected >= baseline);
        var reference = Batch(start, heldOut, count, days);
        var candidate = winner == start ? reference : Batch(winner, heldOut, count, days);
        long control = reference.Sum(row => row.Score), validation = candidate.Sum(row => row.Score);
        var previous = prior is null ? null : prior == winner ? candidate : prior == start ? reference : Batch(prior, heldOut, count, days);
        var pairs = candidate.Zip(reference).ToArray();
        int wins = pairs.Count(p => p.First.Score > p.Second.Score);
        int losses = pairs.Count(p => p.First.Score < p.Second.Score);
        bool promote = Improves(baseline, selected, control, validation) && Generalizes(candidate, reference);
        var chosen = promote ? winner : start;
        var adaptive = start with { AdaptiveExpectations = true };
        var adaptiveOnly = adaptive == winner ? candidate : Batch(adaptive, heldOut, count, days);
        var family = Batch(chosen, heldOut, count, days, family: true);
        var report = new
        {
            days,
            generations,
            first,
            count,
            heldOut,
            evaluated,
            curve,
            baseline,
            selected,
            control,
            validation,
            wins,
            losses,
            promote,
            prior,
            candidate = winner,
            observation = new { lessons = family.Sum(r => r.Lessons), without = promote ? validation : control, withFamily = family.Sum(r => r.Score) },
            samples = new { reference, candidate, adaptiveOnly, family, previous },
            Rules = new { Brain = chosen }
        };
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
