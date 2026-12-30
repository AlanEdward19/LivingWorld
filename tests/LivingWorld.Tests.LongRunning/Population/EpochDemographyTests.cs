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

    internal static string[] EpochIds() =>
        [.. DefaultPeriodSeeder.DataPeriodIds.Where(id => Simulation.Scenarios.Epochs.Declared(JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(id)!)))];

    public static TheoryData<string> Epochs() => [.. EpochIds()];

    /// <summary>O que o julgamento lê de um mundo. A noite da CI grava um por arquivo, como as corridas da vila padrão (<see cref="DefaultVillageCentury.ShardSpec"/>).</summary>
    public sealed record Life(string Epoch, ulong Seed, int Alive, long Births, double PersonYears, long[] DeathsByAge, double[] ExposureByAge, double[] FirstBirths);

    internal static void Write(string dir, Life life) => File.WriteAllText(FileOf(dir, life.Epoch, life.Seed), JsonSerializer.Serialize(life));

    internal static Life Read(string dir, string epoch, ulong seed) => JsonSerializer.Deserialize<Life>(File.ReadAllText(FileOf(dir, epoch, seed)))!;

    private static string FileOf(string dir, string epoch, ulong seed) => Path.Combine(dir, $"epoch-{epoch}-{seed:D2}.json");

    /// <summary>Os mundos do shard <c>k/n</c>: toda época do catálogo × toda semente, em roda.</summary>
    internal static (string Epoch, ulong Seed)[] WorldsOf(string shard)
    {
        var all = EpochIds().SelectMany(epoch => Enumerable.Range(1, Seeds).Select(seed => (epoch, (ulong)seed))).ToArray();
        return [.. DefaultVillageCentury.SeedsOf(shard, 1, all.Length).Select(i => all[(int)i - 1])];
    }

    internal static IReadOnlyList<string> SimulateShardTo(string shard, string dir)
    {
        var worlds = WorldsOf(shard);
        Directory.CreateDirectory(dir);
        Parallel.ForEach(worlds, w => Write(dir, Live(w.Epoch, w.Seed)));
        return [.. worlds.Select(w => FileOf(dir, w.Epoch, w.Seed))];
    }

    private static Life[] Lives(string epoch)
    {
        var lives = new Life[Seeds];
        if (DefaultVillageCentury.ShardSpec is null && DefaultVillageCentury.RunsDir is { } dir)
        {
            for (int i = 0; i < Seeds; i++)
            {
                string file = FileOf(dir, epoch, (ulong)i + 1);
                Assert.True(File.Exists(file), $"LW_CENTURY_DIR sem {Path.GetFileName(file)}: rode os shards do século antes");
                lives[i] = Read(dir, epoch, (ulong)i + 1);
                Assert.Equal((epoch, (ulong)i + 1), (lives[i].Epoch, lives[i].Seed));
            }
            return lives;
        }
        Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i => lives[i] = Live(epoch, (ulong)i + 1));
        return lives;
    }

    internal static Life Live(string epoch, ulong seed, int years = Years)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(epoch)!)!;
        root["Seed"] = seed;
        var (world, made) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        long from = WarmYears * (long)world.Calendar.HoursPerYear;
        var tally = new DemographyTally(world) { MeasureFromTick = from };
        tally.Body.MeasureFromTick = from;
        tally.Reproduction.MeasureFromTick = from;
        var clock = new WorldClock(made.Systems, made.MaxIterationsPerTick, tally);
        for (int month = 0; month < years * world.Calendar.MonthsPerYear && world.AliveNpcIndex.Alive.Count > 0; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            tally.Reproduction.SampleMonth();
            if (month >= WarmYears * world.Calendar.MonthsPerYear) tally.SampleMonth();
        }
        return new Life(epoch, seed, world.AliveNpcIndex.Alive.Count, tally.Births, tally.PersonYears, tally.DeathsByAge, tally.ExposureByAge, [.. tally.Reproduction.MotherAgeAtFirstBirth]);
    }

    [Theory]
    [MemberData(nameof(Epochs))]
    public void An_epoch_of_the_catalog_lives_a_century_inside_the_demography_of_its_time(string epoch)
    {
        var known = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "baselines", "epoch-demography.json")))![epoch];
        Assert.True(known is not null, $"a época '{epoch}' não tem referência com fonte em tests/baselines/epoch-demography.json");
        var reference = known.Deserialize<Reference>()!;

        var tallies = Lives(epoch);
        int[] alive = [.. tallies.Select(t => t.Alive)];

        var bands = Ages.Select(a => new AgeBand(a.To - a.From + 1,
            tallies.Sum(t => Enumerable.Range(a.From, a.To - a.From + 1).Sum(age => t.DeathsByAge[age])),
            tallies.Sum(t => Enumerable.Range(a.From, a.To - a.From + 1).Sum(age => t.ExposureByAge[age])))).ToList();
        double life = LifeTable.LifeExpectancyAtBirth(bands);
        double first = tallies.SelectMany(t => t.FirstBirths).Average();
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
