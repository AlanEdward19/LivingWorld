using System.Text.Json;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1546. A seleÃ§Ã£o sÃ³ vÃª os mundos de treino. O resultado Ã© um bloco Rules.Brain para outro cenÃ¡rio.</summary>
public class BrainEvolutionReport
{
    private sealed record Genome(double LearningPerPoint, int MeanWindow, double RearingPullPerSample, double AdultLearningFloor)
    {
        internal static Genome From(BrainRules r) =>
            new(r.LearningPerPoint, r.MeanWindow, r.RearingPullPerSample, r.AdultLearningFloor);

        internal BrainRules Rules()
        {
            var parsed = ScenarioWorldRules.ReadBrain(JsonSerializer.SerializeToNode(this)!.AsObject());
            if (!parsed.IsSuccess) throw new InvalidOperationException(parsed.Error);
            var valid = BrainRules.Validate(parsed.Value!);
            return valid.Value ?? throw new InvalidOperationException(valid.Error);
        }

        internal Genome Cross(Genome other, WorldRng rng)
        {
            double Gene(double a, double b, double step, double min, double max)
            {
                double parent = rng.NextDouble() < 0.5 ? a : b;
                int direction = (int)(3 * rng.NextDouble()) - 1;
                return Math.Round(Math.Clamp(parent + direction * step, min, max), 4);
            }

            return new(Gene(LearningPerPoint, other.LearningPerPoint, 0.02, 0.01, 0.2),
                (int)Gene(MeanWindow, other.MeanWindow, 8, 8, 96),
                Gene(RearingPullPerSample, other.RearingPullPerSample, 0.01, 0, 0.1),
                Gene(AdultLearningFloor, other.AdultLearningFloor, 0.1, 0.05, 1));
        }
    }

    // Coorte fixa: morrer nÃ£o melhora a mÃ©dia de quem sobrou. Nenhum nome de aÃ§Ã£o entra na seleÃ§Ã£o.
    private static long Score(Genome genome, ulong seed, int days, Action<long>? lessons = null)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        world.UseBrain(genome.Rules() with { LearnFromCaregivers = lessons is not null });
        var cohort = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToArray();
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

        lessons?.Invoke(clock.Systems.OfType<SkillTeachingSystem>().Single().FamilyLessons);
        return sum;
    }

    private static Genome Evolve(Genome start, int generations, WorldRng rng, Func<Genome, long> evaluate)
    {
        var scores = new Dictionary<Genome, long>();
        long Fitness(Genome g)
        {
            if (!scores.TryGetValue(g, out long score)) scores[g] = score = evaluate(g);
            return score;
        }

        Genome first = start, second = start;
        for (int i = 0; i < generations; i++)
        {
            Genome[] candidates = [first, second, first.Cross(second, rng), first.Cross(second, rng), first.Cross(second, rng)];
            // Ordem estÃ¡vel: em empate prevalece a base. Evita duplicar o campeÃ£o entre os pais.
            var ranked = candidates.Distinct().OrderByDescending(Fitness).ToArray();
            first = ranked[0];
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

    [Fact]
    [Trait("Category", "Report")]
    public void Train()
    {
        if (Environment.GetEnvironmentVariable("LW_EVOLVE_OUT") is not { Length: > 0 } output) return;
        int days = int.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_DAYS")!);
        int generations = int.Parse(Environment.GetEnvironmentVariable("LW_EVOLVE_GENERATIONS")!);
        var start = Genome.From(BrainRules.Default);
        long Training(Genome g) => Score(g, 42, days) + Score(g, 43, days);
        var winner = Evolve(start, generations, new WorldRng(42).Derive(1546), Training);
        long baseline = Training(start), selected = Training(winner);
        Assert.True(selected >= baseline);
        long control = Score(start, 44, days), validation = Score(winner, 44, days);
        var chosen = Improves(baseline, selected, control, validation) ? winner : start;
        long lessons = 0;
        long family = Score(chosen, 44, days, count => lessons += count);
        var report = new
        {
            days,
            generations,
            baseline,
            selected,
            control,
            validation,
            candidate = winner,
            observation = new { lessons, without = chosen == start ? control : validation, withFamily = family },
            Rules = new { Brain = chosen }
        };
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
