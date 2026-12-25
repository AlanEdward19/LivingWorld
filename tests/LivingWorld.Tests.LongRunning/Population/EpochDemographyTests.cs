using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#183: cada época do catálogo vive cem anos sem se extinguir, com a esperança de vida, a idade do primeiro filho e a natalidade na faixa que as
/// fontes dão para ela (<c>tests/baselines/epoch-demography.json</c>). Época nova sem referência falha aqui.</summary>
[Trait("Category", "Century")] // 20 sementes × 100 anos por época: roda no --full diário
public class EpochDemographyTests
{
    private const int Seeds = 20, Years = 100, WarmYears = 10;
    private static readonly (int From, int To)[] Ages =
        [(0, 0), (1, 4), (5, 9), (10, 14), (15, 24), (25, 34), (35, 44), (45, 54), (55, 64), (65, 74), (75, 84), (85, 120)];

    public sealed record Range(double Min, double Max, string Source);

    public sealed record Reference(Range LifeExpectancy, Range AgeAtFirstBirth, Range BirthsPer1000);

    public static TheoryData<string> Epochs() =>
        [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => Simulation.Scenarios.Epochs.Declared(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)))];

    private static DemographyTally Live(string epoch, ulong seed, out int alive)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(epoch)!)!;
        root["Seed"] = seed;
        var (world, made) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        long from = WarmYears * (long)world.Calendar.HoursPerYear;
        var tally = new DemographyTally(world) { MeasureFromTick = from };
        tally.Body.MeasureFromTick = from;
        tally.Reproduction.MeasureFromTick = from;
        var clock = new WorldClock(made.Systems, made.MaxIterationsPerTick, tally);
        for (int month = 0; month < Years * world.Calendar.MonthsPerYear && world.AliveNpcIndex.Alive.Count > 0; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            tally.Reproduction.SampleMonth();
            if (month >= WarmYears * world.Calendar.MonthsPerYear) tally.SampleMonth();
        }
        alive = world.AliveNpcIndex.Alive.Count;
        return tally;
    }

    [Theory]
    [MemberData(nameof(Epochs))]
    public void An_epoch_of_the_catalog_lives_a_century_inside_the_demography_of_its_time(string epoch)
    {
        var known = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "baselines", "epoch-demography.json")))![epoch];
        Assert.True(known is not null, $"a época '{epoch}' não tem referência com fonte em tests/baselines/epoch-demography.json");
        var reference = known.Deserialize<Reference>()!;

        var tallies = new DemographyTally[Seeds];
        var alive = new int[Seeds];
        Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            i => tallies[i] = Live(epoch, (ulong)i + 1, out alive[i]));

        var bands = Ages.Select(a => new AgeBand(a.To - a.From + 1,
            tallies.Sum(t => Enumerable.Range(a.From, a.To - a.From + 1).Sum(age => t.DeathsByAge[age])),
            tallies.Sum(t => Enumerable.Range(a.From, a.To - a.From + 1).Sum(age => t.ExposureByAge[age])))).ToList();
        double life = LifeTable.LifeExpectancyAtBirth(bands);
        double first = tallies.SelectMany(t => t.Reproduction.MotherAgeAtFirstBirth).Average();
        double births = 1000 * tallies.Sum(t => t.Births) / tallies.Sum(t => t.PersonYears);
        string seen = FormattableString.Invariant($"{epoch}: e0 {life:F1}, primeiro filho {first:F1}, nascimentos {births:F1} por mil, vivos {string.Join(' ', alive)}");
        Console.WriteLine(seen);

        Assert.All(alive, n => Assert.True(n > 0, seen));
        Inside(life, reference.LifeExpectancy, seen);
        Inside(first, reference.AgeAtFirstBirth, seen);
        Inside(births, reference.BirthsPer1000, seen);
    }

    private static void Inside(double value, Range range, string seen)
    {
        Assert.False(string.IsNullOrWhiteSpace(range.Source));
        Assert.True(value >= range.Min && value <= range.Max, FormattableString.Invariant($"fora de [{range.Min}, {range.Max}] ({range.Source}) — {seen}"));
    }

    private static string RepoRoot()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "LivingWorld.sln"))) root = Directory.GetParent(root)!.FullName;
        return root;
    }
}
