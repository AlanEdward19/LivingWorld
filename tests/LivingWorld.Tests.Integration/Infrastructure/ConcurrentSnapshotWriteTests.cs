using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#156: <see cref="PersistentWorldRunner.Run"/> codifica cada snapshot ao lado dos ticks seguintes. O que chega ao
/// banco é o mesmo que gravar parado em cada fronteira, e o banco segue sem comando entre fronteiras.</summary>
public class ConcurrentSnapshotWriteTests
{
    private const long Day = 24;
    private const long Days = 30; // passa de duas bases (12 diffs cada)

    private sealed class CommandProbe(CountingCommandInterceptor interceptor) : ISimulationSystem
    {
        public List<(long Tick, int Commands)> Seen { get; } = [];
        public string Name => "test-command-probe";
        public TickFrequency Frequency => TickFrequency.Hourly;
        public void Tick(WorldState world, TickContext ctx) => Seen.Add((ctx.CurrentTick, interceptor.Count));
    }

    [Theory]
    [InlineData(31UL)]
    [InlineData(32UL)]
    public void A_run_stores_the_same_rows_as_stopping_to_write_at_every_boundary(ulong seed)
    {
        using var stopped = OpenDb();
        var stoppedSink = new BufferingWorldEventSink();
        var (stoppedWorld, _) = ScenarioRunner.Create(seed);
        var stoppedClock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: stoppedSink);
        var stoppedRunner = new PersistentWorldRunner(new SqliteWorldRepository(stopped), BranchId.Root, Day);
        for (long tick = 1; tick <= Days * Day; tick++)
        {
            stoppedClock.Tick(stoppedWorld);
            if (tick % Day == 0) stoppedRunner.Snapshot(stoppedWorld, stoppedSink);
        }

        using var concurrent = OpenDb();
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(seed);
        new PersistentWorldRunner(new SqliteWorldRepository(concurrent), BranchId.Root, Day)
            .Run(world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink), sink, Days * Day);

        Assert.Equal(Days, concurrent.Snapshots.Count());
        Assert.Equal(Rows(stopped), Rows(concurrent));
        Assert.Equal(Events(stopped), Events(concurrent));
    }

    [Fact]
    public void A_run_touches_the_database_only_at_snapshot_boundaries()
    {
        var interceptor = new CountingCommandInterceptor();
        using var context = OpenDb(interceptor);
        var probe = new CommandProbe(interceptor);
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(33);
        new PersistentWorldRunner(new SqliteWorldRepository(context), BranchId.Root, Day)
            .Run(world, new WorldClock([.. ScenarioRunner.DefaultSystems(), probe], sink: sink), sink, 5 * Day);

        var commandsPerDay = probe.Seen.Where(s => s.Tick > 0).GroupBy(s => (s.Tick - 1) / Day)
            .Select(day => day.Select(s => s.Commands).Distinct().Count()).ToList();
        Assert.Equal(5, commandsPerDay.Count);
        Assert.All(commandsPerDay, distinct => Assert.Equal(1, distinct));
        Assert.True(probe.Seen[^1].Commands > probe.Seen[0].Commands, "as fronteiras gravam");
        Assert.True(interceptor.Count > probe.Seen[^1].Commands, "a última gravação entra ao fim da corrida");
    }

    [Fact]
    public void A_tick_that_throws_still_leaves_the_last_frozen_snapshot_in_the_database()
    {
        using var context = OpenDb();
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(34);
        var runner = new PersistentWorldRunner(new SqliteWorldRepository(context), BranchId.Root, Day);
        var clock = new WorldClock([.. ScenarioRunner.DefaultSystems(), new Bomb(atTick: Day + 5)], sink: sink);

        Assert.Throws<InvalidOperationException>(() => runner.Run(world, clock, sink, 2 * Day));

        Assert.Equal(Day, Assert.Single(context.Snapshots).Tick);
    }

    [Fact]
    public void Two_processes_store_the_same_rows()
    {
        string first = WorkersProcess.RunDigest($"snapshot-rows 35 {20 * Day} {Day}");
        string second = WorkersProcess.RunDigest($"snapshot-rows 35 {20 * Day} {Day}");

        Assert.Equal(64, first.Length);
        Assert.Equal(first, second);
    }

    private sealed class Bomb(long atTick) : ISimulationSystem
    {
        public string Name => "test-bomb";
        public TickFrequency Frequency => TickFrequency.Hourly;
        public void Tick(WorldState world, TickContext ctx)
        {
            if (ctx.CurrentTick >= atTick) throw new InvalidOperationException("bomba");
        }
    }

    private static List<(long, long?, string, string, string)> Rows(WorldDbContext context) =>
        [.. context.Snapshots.AsNoTracking().OrderBy(s => s.Tick).AsEnumerable()
            .Select(s => (s.Tick, s.BaseTick, s.CanonicalHash, s.VolatileHash, Convert.ToHexString(s.Binary!)))];

    private static List<(long, int, string, string)> Events(WorldDbContext context) =>
        [.. new SqliteWorldRepository(context).LoadEvents(BranchId.Root).Select(e => (e.Tick, e.Sequence, e.Kind, e.Payload))];

    private static WorldDbContext OpenDb(CountingCommandInterceptor? interceptor = null)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection);
        if (interceptor is not null) options.AddInterceptors(interceptor);
        var context = new WorldDbContext(options.Options);
        context.Database.Migrate();
        return context;
    }
}
