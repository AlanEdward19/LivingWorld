using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#690, ADR-0068: a linha derivada nasce de um instante gravado da mãe, no mesmo arquivo, sem que a mãe mude.</summary>
public sealed class BranchLineTests : IDisposable
{
    private const int Day = 24;
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly WorldDbContext _context;
    private readonly SqliteWorldRepository _repository;
    private readonly BranchLine _root;
    private readonly PersistentWorldRunner _mother;

    public BranchLineTests()
    {
        _connection.Open();
        _context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(_connection).Options);
        _context.Database.Migrate();
        _repository = new SqliteWorldRepository(_context, resetOnTickZero: false);
        _root = new BranchLine(_repository, BranchId.Root);
        _mother = new PersistentWorldRunner(_repository, BranchId.Root, Day, line: _root);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private static WorldState NewWorld(int population = 12)
    {
        var (world, _) = ScenarioRunner.Create(690, initialPopulation: population);
        world.UseMultiverse(new MultiverseRules());
        return world;
    }

    private static void Run(PersistentWorldRunner runner, WorldState world, int days)
    {
        var sink = new BufferingWorldEventSink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        runner.Run(world, clock, sink, days * Day);
    }

    private (BranchLine Line, PersistentWorldRunner Runner, WorldState World) Fork(BranchLine parent, WorldState motherWorld, int branch, long tick, string intervention)
    {
        long ms = tick * WorldMillis.PerHour;
        ulong seed = UniverseSeed.Branch(motherWorld.Seed, ms, intervention);
        var line = parent.Child(new BranchId(branch), tick);
        var runner = new PersistentWorldRunner(_repository, line.Branch, Day, line: line);
        var world = runner.OpenFork(seed, UniverseLineage.ChildOf(motherWorld.Multiverse!.Lineage, motherWorld.Seed, ms, intervention, seed));
        return (line, runner, world);
    }

    private string Stored(BranchId branch) => string.Join('\n', _context.Snapshots.AsNoTracking()
        .Where(s => s.BranchId == branch.Value).OrderBy(s => s.Tick).AsEnumerable()
        .Select(s => $"{s.Tick} {s.CanonicalHash} {s.VolatileHash} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s.Binary!))}"));

    [Fact]
    public void Fork_starts_as_the_mother_was_and_never_changes_her()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        Run(_mother, mother, 20);
        string stored = Stored(BranchId.Root), live = WorldSnapshot.CanonicalHash(mother);
        var atTen = _mother.LoadAt(10 * Day)!;

        var (_, runner, child) = Fork(_root, mother, 1, 10 * Day, "admin-1");

        Assert.Equal(10 * Day, child.CurrentDate.TotalHours);
        Assert.Equal(new BranchId(1), child.BranchId);
        Assert.NotEqual(mother.Seed, child.Seed);
        Assert.Equal(atTen.Npcs.Select(n => (n.Id, n.Name, n.Wallet, n.Health)), child.Npcs.Select(n => (n.Id, n.Name, n.Wallet, n.Health)));
        Run(runner, child, 40);
        Assert.Equal(stored, Stored(BranchId.Root));
        Assert.Equal(live, WorldSnapshot.CanonicalHash(mother));
        Assert.Equal(WorldSnapshot.CanonicalHash(child), WorldSnapshot.CanonicalHash(runner.LoadLatest()!));
    }

    [Fact]
    public void Fork_diverges_by_luck_but_people_keep_who_they_are()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        var (_, runner, child) = Fork(_root, mother, 1, 0, "admin-1");
        Run(_mother, mother, 60);
        Run(runner, child, 60);

        Assert.NotEqual(mother.Npcs.Select(n => (n.Id, n.Wallet, n.Health, n.CurrentLocation)), child.Npcs.Select(n => (n.Id, n.Wallet, n.Health, n.CurrentLocation)));
        foreach (var npc in mother.Npcs)
            if (child.Npcs.FirstOrDefault(n => n.Id == npc.Id) is { } same)
                Assert.Equal((npc.Name, npc.Sex, npc.BirthDate, npc.MotherId), (same.Name, same.Sex, same.BirthDate, same.MotherId));
    }

    [Fact]
    public void Same_fork_opened_twice_gives_the_same_line()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        Run(_mother, mother, 5);
        var first = Fork(_root, mother, 1, 3 * Day, "admin-1");
        var again = Fork(_root, mother, 1, 3 * Day, "admin-1");
        var other = Fork(_root, mother, 2, 3 * Day, "admin-2");
        Run(first.Runner, first.World, 15);
        var sink = new BufferingWorldEventSink();
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink).Run(again.World, 15 * Day);
        Run(other.Runner, other.World, 15);

        Assert.Equal(WorldSnapshot.CanonicalHash(first.World), WorldSnapshot.CanonicalHash(again.World));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(first.World), WorldSnapshot.CanonicalHash(other.World));
    }

    [Fact]
    public void Simulating_in_two_steps_with_a_save_between_equals_simulating_directly()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        var (_, runner, direct) = Fork(_root, mother, 1, 0, "admin-1");
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()).Run(direct, 45 * Day);

        var half = runner.LoadLatest()!;
        Run(runner, half, 17);
        var resumed = runner.LoadLatest()!;
        Run(runner, resumed, 28);

        Assert.Equal(WorldSnapshot.CanonicalHash(direct), WorldSnapshot.CanonicalHash(resumed));
    }

    [Fact]
    public void A_new_line_costs_a_sliver_of_the_mother_and_grows_with_divergence()
    {
        var mother = NewWorld(40);
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        Run(_mother, mother, 24);
        var rows = _repository.SnapshotTicks(BranchId.Root).Select(t => _repository.LoadSnapshotAt(BranchId.Root, t)!).ToList();
        var lastBase = rows.Last(r => r.BaseTick is null);
        long full = lastBase.Binary!.Length;

        // no instante de uma base: só a identidade da linha; entre duas bases: o mesmo diff que a mãe já pagou ali, mais a identidade
        var (line, runner, child) = Fork(_root, mother, 1, lastBase.Tick, "admin-1");
        long born = line.OwnBytes();
        Assert.True(born < full / 20, $"a linha nasceu com {born} bytes; o mundo inteiro tem {full}");
        var between = rows.Last(r => r.BaseTick is not null && r.Tick < lastBase.Tick);
        long bornBetween = Fork(_root, mother, 2, between.Tick, "admin-2").Line.OwnBytes();
        Assert.True(bornBetween < between.Binary!.Length + full / 20, $"{bornBetween} bytes; o diff da mãe ali tem {between.Binary.Length}");

        Run(runner, child, 5);
        Assert.True(line.OwnBytes() > born);
    }

    /// <summary>A base da filha é da mãe: se a mãe regrava o mesmo instante (salvar com o mundo parado depois de agir), a antiga vai para
    /// a prateleira da filha, que continua lendo o mundo de que saiu.</summary>
    [Fact]
    public void Mother_overwriting_the_fork_instant_does_not_break_the_child()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        var (_, runner, child) = Fork(_root, mother, 1, 0, "admin-1");
        string hash = WorldSnapshot.CanonicalHash(child);
        mother.Npcs[0].SetHealth(42);
        _mother.Snapshot(mother, new BufferingWorldEventSink());

        Assert.Equal(42, _mother.LoadLatest()!.Npcs[0].Health);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(runner.LoadLatest()!));
    }

    [Fact]
    public void A_line_opened_from_a_line_reads_its_base_through_both()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        Run(_mother, mother, 4);
        var child = Fork(_root, mother, 1, 2 * Day, "admin-1");
        Run(child.Runner, child.World, 2);
        var grandchild = Fork(child.Line, child.World, 2, 3 * Day, "admin-2");
        Run(grandchild.Runner, grandchild.World, 30);

        Assert.Equal(mother.Seed, grandchild.World.Multiverse!.Lineage!.OriginSeed);
        Assert.Equal(WorldSnapshot.CanonicalHash(grandchild.World), WorldSnapshot.CanonicalHash(grandchild.Runner.LoadLatest()!));
        Assert.Equal([0L, 24L, 48L, 72L], grandchild.Line.Instants().Take(4).Select(i => i.Tick));
        Assert.Equal(2 * Day * WorldMillis.PerHour, UniverseLineage.SharedUntilMs(mother.Seed, null, grandchild.World.Seed, grandchild.World.Multiverse.Lineage));
    }

    [Fact]
    public void A_line_refuses_to_write_its_past()
    {
        var mother = NewWorld();
        _mother.Snapshot(mother, new BufferingWorldEventSink());
        Run(_mother, mother, 3);
        var old = _mother.LoadAt(Day)!;
        var error = Assert.Throws<InvalidOperationException>(() => _mother.Snapshot(old, new BufferingWorldEventSink()));
        Assert.Contains("escrita retroativa", error.Message);
    }

    [Fact]
    public void Saving_twice_at_the_same_instant_keeps_both_batches_of_events()
    {
        var mother = NewWorld();
        var sink = new BufferingWorldEventSink();
        sink.Record(new WorldEvent(0, WorldEventKind.Minted, "a", 1, null, "Test"));
        _mother.Snapshot(mother, sink);
        sink.Record(new WorldEvent(0, WorldEventKind.Minted, "b", 2, null, "Test"));
        _mother.Snapshot(mother, sink);
        Assert.Equal(["a", "b"], _repository.LoadEvents(BranchId.Root).Select(e => e.Payload));
    }
}
