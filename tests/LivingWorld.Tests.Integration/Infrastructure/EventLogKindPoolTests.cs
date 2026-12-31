using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#156: gravar não relê o log inteiro nem guarda na memória o que já foi para o banco, e as linhas saem iguais às de um
/// repositório que relê tudo a cada gravação.</summary>
public class EventLogKindPoolTests
{
    private static readonly WorldEventKind[] Kinds = [WorldEventKind.Birth, WorldEventKind.Death, WorldEventKind.Hired, WorldEventKind.Fired, WorldEventKind.Trade];

    private static WorldEvent[] Batch(long tick) =>
        [.. Enumerable.Range(0, 6).Select(i => new WorldEvent(tick - i / 2, Kinds[(int)(tick / 24 * 3 + i) % Kinds.Length], $"{tick}|{i}"))];

    [Fact]
    public void Rows_are_the_same_as_those_of_a_repository_that_rereads_the_log_every_time()
    {
        using var keptConnection = Open();
        using var freshConnection = Open();
        using var keptContext = Context(keptConnection);
        var kept = new SqliteWorldRepository(keptContext);
        for (long tick = 24; tick <= 240; tick += 24)
        {
            Save(kept, tick);
            using var context = Context(freshConnection);
            Save(new SqliteWorldRepository(context), tick); // repositório novo: pool lido do banco
        }

        Assert.Equal(Stored(freshConnection), Stored(keptConnection));
        Assert.Equal(60, kept.LoadEvents(BranchId.Root).Count);
        Assert.All(kept.LoadEvents(BranchId.Root), e => Assert.Contains(e.Kind, Kinds.Select(k => k.ToString())));
    }

    [Fact]
    public void Another_writer_between_two_saves_is_noticed()
    {
        using var connection = Open();
        using var context = Context(connection);
        var first = new SqliteWorldRepository(context);
        first.SaveSnapshotWithEvents(BranchId.Root, 24, "", "h", "v", [new WorldEvent(24, WorldEventKind.Birth, "a")]);
        using (var other = Context(connection))
            new SqliteWorldRepository(other).SaveSnapshotWithEvents(BranchId.Root, 48, "", "h", "v", [new WorldEvent(48, WorldEventKind.Trade, "b")]);

        first.SaveSnapshotWithEvents(BranchId.Root, 72, "", "h", "v", [new WorldEvent(72, WorldEventKind.Death, "c"), new WorldEvent(72, WorldEventKind.Trade, "d")]);

        Assert.Equal(["Birth", "Trade", "Death", "Trade"], first.LoadEvents(BranchId.Root).Select(e => e.Kind));
    }

    [Fact]
    public void A_new_world_in_the_same_slot_does_not_point_at_the_kinds_of_the_old_one()
    {
        using var connection = Open();
        using var context = Context(connection);
        var repository = new SqliteWorldRepository(context);
        repository.SaveSnapshotWithEvents(BranchId.Root, 24, "", "h", "v", [new WorldEvent(24, WorldEventKind.Birth, "a"), new WorldEvent(24, WorldEventKind.Trade, "b")]);

        repository.SaveSnapshotWithEvents(BranchId.Root, 0, "", "h", "v", [new WorldEvent(0, WorldEventKind.Trade, "c")]);

        Assert.Equal(["Trade"], repository.LoadEvents(BranchId.Root).Select(e => e.Kind));
    }

    [Fact]
    public void A_saved_block_and_its_events_do_not_stay_in_the_context()
    {
        using var connection = Open();
        using var context = Context(connection);
        var repository = new SqliteWorldRepository(context);
        for (long tick = 24; tick <= 120; tick += 24) Save(repository, tick);
        repository.LoadLatestSnapshot(BranchId.Root);
        repository.LoadEvents(BranchId.Root);

        Assert.Empty(context.ChangeTracker.Entries());

        // a mesma linha gravada de novo continua sendo uma só, com o conteúdo novo
        repository.SaveSnapshotWithEvents(BranchId.Root, 120, "", "outro", "v", []);
        Assert.Equal("outro", repository.LoadSnapshotAt(BranchId.Root, 120)!.CanonicalHash);
    }

    private static void Save(SqliteWorldRepository repository, long tick) =>
        repository.SaveSnapshotWithEvents(BranchId.Root, tick, "", $"h{tick}", "v", Batch(tick), [1, 2, 3]);

    private static List<(long, int, string, string)> Stored(SqliteConnection connection)
    {
        using var context = Context(connection);
        return context.Set<EventLogRecord>().AsNoTracking().OrderBy(e => e.Tick).ThenBy(e => e.Sequence).AsEnumerable()
            .Select(e => (e.Tick, e.Sequence, e.Kind, e.Payload)).ToList();
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = Context(connection);
        context.Database.Migrate();
        return connection;
    }

    private static WorldDbContext Context(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
}
