using LivingWorld.Infrastructure.EfCore;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#326 (ADR-0061): o banco do host dá a cada contexto a sua conexão; o arquivo fica em WAL e o <c>:memory:</c>
/// continua sendo um banco só para todos os contextos do mesmo host.</summary>
public class WorldDatabaseTests
{
    [Fact]
    public void Open_on_a_file_turns_on_wal_for_every_connection()
    {
        string root = Path.Combine(Path.GetTempPath(), "lw-326-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            using var database = WorldDatabase.Open($"Data Source={Path.Combine(root, "world.db")};Pooling=False");
            using var context = new WorldDbContext(database.Options);
            context.Database.OpenConnection();
            using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";

            Assert.Equal("wal", command.ExecuteScalar());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Open_in_memory_gives_every_context_its_own_connection_to_the_same_database()
    {
        using var database = WorldDatabase.Open("Data Source=:memory:");
        using (var migration = new WorldDbContext(database.Options)) migration.Database.Migrate();
        using var first = new WorldDbContext(database.Options);
        using var second = new WorldDbContext(database.Options);
        first.Database.OpenConnection();
        second.Database.OpenConnection();

        Assert.NotSame(first.Database.GetDbConnection(), second.Database.GetDbConnection());
        Assert.Empty(second.Database.GetPendingMigrations()); // o segundo enxerga a migração feita por outro contexto
    }

    [Fact]
    public void Open_in_memory_twice_gives_two_separate_databases()
    {
        using var migrated = WorldDatabase.Open("Data Source=:memory:");
        using (var context = new WorldDbContext(migrated.Options)) context.Database.Migrate();
        using var fresh = WorldDatabase.Open("Data Source=:memory:");
        using var other = new WorldDbContext(fresh.Options);

        Assert.NotEmpty(other.Database.GetPendingMigrations()); // cada host (WebApplicationFactory) tem o seu banco
    }
}
