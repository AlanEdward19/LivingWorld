using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Tests.Shared.Baselines;
using LivingWorld.Tests.Shared.Performance;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.LongRunning.Performance;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ScalePerformanceCollection
{
    public const string Name = "Scale performance";
}

/// <summary>PERF-02: sensor de escala no gate — 1 mês-sim, população pequena.
/// População grande (5k) fica em Category=Scenario.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Timing")] // assert de tempo de relógio: fase quieta do verify.sh
public class ScaleScenarioSensorTests
{
    private const long OneMonthTicks = 30 * 24;
    private const int Seed = 42;

    private static readonly string BaselinesDir = FindRepoRoot("tests", "baselines");

    public sealed record ScaleSensorSample(
        double MicrosPerAliveNpcTick,
        double BytesAllocPerTick,
        double BytesPerAliveNpcPerYear);

    private sealed record Ticks(double MicrosPerAliveNpcTick, double BytesPerTick, double OwnBytesPerTick);

    [Theory]
    [InlineData(ScaleScenarioFixture.PopulationSmall)]
    /// <summary>Disco é determinístico; µs/alloc só teto absoluto (variância de GC/carga).</summary>
    public void One_month_scale_run_stays_within_recorded_baseline(int initialPopulation)
    {
        AssertWithinBaseline(initialPopulation);
    }

    /// <summary>#583: o disco é conta exata e não depende da máquina: conferido em todo PR (scripts/world-baselines.sh), com a mesma folga de 1%.</summary>
    [Theory]
    [Trait("Baseline", "World")]
    [InlineData(ScaleScenarioFixture.PopulationSmall)]
    [InlineData(ScaleScenarioFixture.PopulationLarge)]
    public void Stored_bytes_per_person_stay_at_the_recorded_level(int population) => AssertInRelativeBand(
        MeasureDiskBytesPerAliveNpcPerYear(population), LoadBaseline()[population.ToString()].BytesPerAliveNpcPerYear, 0.01);

    [Fact]
    public void Scale_fixture_seeds_fauna_and_flora_at_declared_mass()
    {
        const int pop = ScaleScenarioFixture.PopulationSmall;
        var (world, _) = ScaleScenarioFixture.CreateWorld((ulong)Seed, pop);
        int expected = EcologyScenarioSeeder.EcologyMassCount(pop);
        Assert.Equal(expected, world.Fauna.Count);
        Assert.Equal(expected, world.Flora.Count);
        Assert.Contains(world.Fauna, a => a.Species == "wolf" && a.IsAlive);
        Assert.Contains(world.Fauna, a => a.Species == "rabbit" && a.IsAlive);
    }

    [Theory]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Heavy")]
    [InlineData(ScaleScenarioFixture.PopulationLarge)]
    public void One_month_large_population_stays_within_recorded_baseline(int initialPopulation)
    {
        AssertWithinBaseline(initialPopulation);
    }

    [Fact(Skip = "Regravar: dotnet test --filter ZZZ_record_scale_sensor_baseline")]
    public void ZZZ_record_scale_sensor_baseline()
    {
        var actual = new Dictionary<int, ScaleSensorSample>
        {
            [ScaleScenarioFixture.PopulationSmall] = Measure(ScaleScenarioFixture.PopulationSmall),
            [ScaleScenarioFixture.PopulationLarge] = Measure(ScaleScenarioFixture.PopulationLarge),
        };
        BaselineFixture.Record(BaselinesDir, "scale-sensor", actual);
        WakeEffectRatchet.Record(ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge); // #152: a catraca fica
    }

    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Measure")]
    public void Record_scale_storage_baseline_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_SCALE_STORAGE") != "1") return;
        string path = Path.Combine(BaselinesDir, "scale-sensor.json");
        var baseline = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (int population in new[] { ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge })
            baseline[population.ToString()]!["BytesPerAliveNpcPerYear"] = MeasureDiskBytesPerAliveNpcPerYear(population);
        // CPU e alocação continuam presos aos limites anteriores; só o novo grafo persistido é recalibrado.
        File.WriteAllText(path, baseline.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    /// <summary>#153: aperta só o teto da alocação por tick; não regrava para cima.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Measure")]
    public void Record_scale_allocation_baseline_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_SCALE_ALLOCATION") != "1") return;
        string path = Path.Combine(BaselinesDir, "scale-sensor.json");
        var baseline = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        foreach (int population in new[] { ScaleScenarioFixture.PopulationSmall, ScaleScenarioFixture.PopulationLarge })
        {
            var row = baseline[population.ToString()]!;
            row["BytesAllocPerTick"] = Math.Min(row["BytesAllocPerTick"]!.GetValue<double>(), Math.Ceiling(MeasureTicks(population).BytesPerTick));
        }
        File.WriteAllText(path, baseline.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private static void AssertWithinBaseline(int initialPopulation)
    {
        var baseline = LoadBaseline()[initialPopulation.ToString()];
        double micros = double.PositiveInfinity;
        var allocation = SteadyAllocation.Of(baseline.BytesAllocPerTick * 1.05, () =>
        {
            var ticks = MeasureTicks(initialPopulation);
            if (double.IsInfinity(micros)) micros = ticks.MicrosPerAliveNpcTick; // o tempo vale da primeira, como antes
            return (ticks.BytesPerTick, ticks.OwnBytesPerTick);
        });
        var sample = new ScaleSensorSample(micros, allocation.BytesPerTick, MeasureDiskBytesPerAliveNpcPerYear(initialPopulation));

        AssertInRelativeBand(
            sample.BytesPerAliveNpcPerYear, baseline.BytesPerAliveNpcPerYear, 0.01);

        // custo com doença, clima e furto desligados (o padrão): alocação por tick presa à baseline (+5%, estável entre máquinas);
        // tempo só com folga larga (10x) porque µs varia com a máquina e a carga — pega regressão grosseira, não ruído.
        Assert.True(
            sample.BytesAllocPerTick <= baseline.BytesAllocPerTick * 1.05,
            $"BytesAllocPerTick={sample.BytesAllocPerTick:F0} passa de 105% da baseline {baseline.BytesAllocPerTick:F0} ({allocation.Seen})");
        Assert.True(
            sample.MicrosPerAliveNpcTick <= baseline.MicrosPerAliveNpcTick * 10,
            $"MicrosPerAliveNpcTick={sample.MicrosPerAliveNpcTick:F2} passa de 10x a baseline {baseline.MicrosPerAliveNpcTick:F2}");

        // snapshot-positional-binary AC 4: no fixture de 1.000 NPCs, no máximo 50% dos 131.737 B/NPC/ano medidos em JSON
        if (initialPopulation == ScaleScenarioFixture.PopulationSmall)
            Assert.True(sample.BytesPerAliveNpcPerYear <= 0.5 * 131_737, $"{sample.BytesPerAliveNpcPerYear:F0} B/NPC/ano passa de 50% de 131.737");

        var rules = PerfRules.ScaleSensorInitial;
        Assert.True(
            sample.MicrosPerAliveNpcTick <= rules.MaxMicrosPerAliveNpcTick,
            $"MicrosPerAliveNpcTick={sample.MicrosPerAliveNpcTick:F2} excede teto {rules.MaxMicrosPerAliveNpcTick}");
        Assert.True(
            sample.BytesAllocPerTick <= rules.MaxBytesAllocPerTick,
            $"BytesAllocPerTick={sample.BytesAllocPerTick:F0} excede teto {rules.MaxBytesAllocPerTick}");
        Assert.True(
            sample.BytesPerAliveNpcPerYear <= rules.MaxBytesPerAliveNpcPerYear,
            $"BytesPerAliveNpcPerYear={sample.BytesPerAliveNpcPerYear:F0} excede teto {rules.MaxBytesPerAliveNpcPerYear}");
    }

    private static Dictionary<string, ScaleSensorSample> LoadBaseline()
    {
        var path = Path.Combine(BaselinesDir, "scale-sensor.json");
        return JsonSerializer.Deserialize<Dictionary<string, ScaleSensorSample>>(File.ReadAllText(path))!;
    }

    private static void AssertInRelativeBand(double actual, double expected, double relativeTolerance)
    {
        if (expected == 0)
        {
            Assert.Equal(expected, actual);
            return;
        }

        double low = expected * (1 - relativeTolerance);
        double high = expected * (1 + relativeTolerance);
        Assert.True(
            actual >= low && actual <= high,
            $"esperado ~{expected}, obtido {actual} (faixa {low}–{high})");
    }

    private static ScaleSensorSample Measure(int initialPopulation)
    {
        var ticks = MeasureTicks(initialPopulation);
        return new ScaleSensorSample(ticks.MicrosPerAliveNpcTick, ticks.BytesPerTick, MeasureDiskBytesPerAliveNpcPerYear(initialPopulation));
    }

    private static Ticks MeasureTicks(int initialPopulation)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld((ulong)Seed, initialPopulation);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long aliveNpcTicks = 0;
        long beforeAlloc = GC.GetTotalAllocatedBytes(precise: true), beforeOwn = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();

        for (long t = 0; t < OneMonthTicks; t++)
        {
            aliveNpcTicks += world.Npcs.Count(n => n.IsAlive);
            clock.Tick(world);
        }

        sw.Stop();
        long ownDelta = GC.GetAllocatedBytesForCurrentThread() - beforeOwn;
        long allocDelta = GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;

        return new Ticks(sw.Elapsed.TotalMicroseconds / Math.Max(1, aliveNpcTicks), (double)allocDelta / OneMonthTicks, (double)ownDelta / OneMonthTicks);
    }

    private static double MeasureDiskBytesPerAliveNpcPerYear(int initialPopulation)
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();

        var repository = new SqliteWorldRepository(context);
        var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: OneMonthTicks);
        var sink = new BufferingWorldEventSink();
        var (world, clock) = ScaleScenarioFixture.CreateWorld((ulong)Seed, initialPopulation);

        runner.Run(world, clock, sink, OneMonthTicks);

        int alive = Math.Max(1, world.Npcs.Count(n => n.IsAlive));
        long snapshotBytes = repository.LoadLatestSnapshot(BranchId.Root)!.Binary!.Length;
        long eventBytes = repository.LoadEvents(BranchId.Root)
            .Sum(e => Encoding.UTF8.GetByteCount(e.Kind) + Encoding.UTF8.GetByteCount(e.Payload));

        double monthFactor = 12.0;
        return (snapshotBytes + eventBytes) * monthFactor / alive;
    }

    private static string FindRepoRoot(params string[] tail)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir is null
            ? throw new InvalidOperationException("LivingWorld.sln não encontrado")
            : Path.Combine([dir, .. tail]);
    }
}
