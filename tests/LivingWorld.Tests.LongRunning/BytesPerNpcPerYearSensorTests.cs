using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.LongRunning;

/// <summary>Disco por pessoa viva por ano na vila padrão persistida por 10 anos (#156): blocos de snapshot (um por mês, base a
/// cada 12 diffs) mais o log de eventos, nos anos <see cref="FirstYear"/>–10, depois do transitório da criação do mundo.
/// <c>tests/baselines/bytes-per-npc-year.json</c> guarda as 20 seeds; o teto do cenário é a pior delas mais
/// <see cref="CeilingSlack"/>. Era 80.000, várias vezes o medido, e não pegava regressão.</summary>
public class BytesPerNpcPerYearSensorTests
{
    private const int Years = 10;

    /// <summary>As relações da vila ainda estão se formando nos três primeiros anos: o disco por pessoa sobe até o quarto.</summary>
    private const int FirstYear = 4;

    /// <summary>Folga da seed contra ela mesma. A corrida é determinística; a folga é para o mundo mudar um pouco entre PRs.</summary>
    private const double SeedTolerance = 0.10;

    /// <summary>Folga declarada do teto do cenário sobre a pior das 20 seeds.</summary>
    private const double CeilingSlack = 0.10;

    private const string RecordVariable = "LW_RECORD_BYTES_PER_NPC_YEAR";

    /// <summary>Bytes por pessoa viva por ano: blocos, log, e os blocos se as relações fossem gravadas em dobro (mutação).</summary>
    public sealed record Disk(double Snapshots, double Events, double SnapshotsWithRelationshipsTwice)
    {
        public double Total => Snapshots + Events;
    }

    [Fact]
    public void Ten_years_of_the_default_village_stay_within_the_stationary_disk_baseline()
    {
        const ulong seed = 42;
        var disk = Measure(seed);
        double recorded = Recorded()[seed.ToString(CultureInfo.InvariantCulture)];

        Assert.Null(Verdict(disk.Total, recorded));
        Assert.True(disk.Total <= ScenarioRunner.DefaultMaxBytesPerNpcPerYear, $"{disk.Total:F0} passa do teto do cenário {ScenarioRunner.DefaultMaxBytesPerNpcPerYear}");
        // Par de mutação: dobrar o estado de um sistema (as relações) reprova.
        Assert.StartsWith("Disco subiu", Verdict(disk.SnapshotsWithRelationshipsTwice + disk.Events, recorded));
    }

    [Fact]
    public void The_scenario_ceiling_comes_from_the_baseline()
    {
        long ceiling = Ceiling(Recorded().Values);

        Assert.Equal(ScenarioRunner.DefaultMaxBytesPerNpcPerYear, ceiling);
        foreach (var file in new[] { "default.json", "test-civilization.json" })
        {
            var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", file)))!;
            Assert.Equal(ceiling, scenario["MaxBytesPerNpcPerYear"]!.GetValue<long>());
        }
    }

    /// <summary>Regrava as 20 seeds (e a 42 do gate): <c>LW_RECORD_BYTES_PER_NPC_YEAR=1 bash scripts/test.sh --project longrunning
    /// --filter Record_bytes_per_npc_year</c>. Depois, o teto novo vai para os cenários e o <c>ScenarioRunner</c>.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Category", "Measure")]
    public void Record_bytes_per_npc_year_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable(RecordVariable) != "1") return;
        var seeds = Enumerable.Range(1, 20).Append(42).Select(seed => (ulong)seed).ToArray();
        var totals = new double[seeds.Length];
        Parallel.For(0, seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => totals[i] = Measure(seeds[i]).Total);
        var bySeed = seeds.Zip(totals).ToDictionary(p => p.First.ToString(CultureInfo.InvariantCulture), p => Math.Round(p.Second));
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(bySeed, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private static string? Verdict(double actual, double recorded)
    {
        string numbers = string.Create(CultureInfo.InvariantCulture, $"{actual:F0} contra {recorded:F0} bytes por pessoa viva por ano, folga {SeedTolerance:P0}");
        if (actual > recorded * (1 + SeedTolerance)) return $"Disco subiu: {numbers}";
        if (actual < recorded * (1 - SeedTolerance)) return $"Disco desceu: {numbers}. Regrave de propósito ({RecordVariable}=1) para o ganho não se perder";
        return null;
    }

    /// <summary>A pior seed mais a folga, arredondada para a centena de cima.</summary>
    private static long Ceiling(IEnumerable<double> recorded) => (long)Math.Ceiling(recorded.Max() * (1 + CeilingSlack) / 100) * 100;

    private static Disk Measure(ulong seed)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();

        var repository = new SqliteWorldRepository(context);
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(seed);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: world.Calendar.HoursPerMonth);

        long firstTick = (FirstYear - 1) * world.Calendar.HoursPerYear;
        long blocks = 0, relationships = 0, aliveMonths = 0;
        for (int month = 1; month <= Years * world.Calendar.MonthsPerYear; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            runner.Snapshot(world, sink);
            if (world.CurrentDate.TotalHours <= firstTick) continue;
            aliveMonths += world.AliveNpcIndex.Alive.Count;
            blocks += repository.LoadLatestSnapshot(BranchId.Root)!.Binary!.Length;
            relationships += CompressedSection(world, nameof(WorldState.Relationships));
        }

        long events = repository.LoadEvents(BranchId.Root).Where(e => e.Tick > firstTick)
            .Sum(e => (long)Encoding.UTF8.GetByteCount(e.Kind) + Encoding.UTF8.GetByteCount(e.Payload));
        double aliveYears = (double)aliveMonths / world.Calendar.MonthsPerYear;
        return new Disk(blocks / aliveYears, events / aliveYears, (blocks + relationships) / aliveYears);
    }

    private static int CompressedSection(WorldState world, string section)
    {
        using var document = JsonDocument.Parse(WorldSnapshot.Serialize(world));
        var json = Encoding.UTF8.GetBytes(document.RootElement.GetProperty(section).GetRawText());
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(json.Length)];
        Assert.True(BrotliEncoder.TryCompress(json, compressed, out int written, quality: 4, window: 22));
        return written;
    }

    private static Dictionary<string, double> Recorded() =>
        JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(BaselinePath()))!;

    private static string BaselinePath() => Path.Combine(RepoRoot(), "tests", "baselines", "bytes-per-npc-year.json");

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
