using System.Security.Cryptography;
using System.Text;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Workers;

/// <summary>SHA-256 de tudo que uma corrida persistida grava (tick, base, hashes e bloco de cada snapshot, e o event log), com
/// a codificação correndo ao lado do relógio (#156).</summary>
internal static class SnapshotRowsDigest
{
    public static string Compute(ulong seed, long ticks, long interval)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        var sink = new BufferingWorldEventSink();
        var (world, _) = ScenarioRunner.Create(seed);
        new PersistentWorldRunner(repository, BranchId.Root, interval)
            .Run(world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink), sink, ticks);

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var row in context.Snapshots.AsNoTracking().Where(s => s.BranchId == BranchId.Root.Value).OrderBy(s => s.Tick))
        {
            sha.AppendData(Encoding.UTF8.GetBytes($"{row.Tick}|{row.BaseTick}|{row.CanonicalHash}|{row.VolatileHash}|"));
            sha.AppendData(row.Binary!);
        }

        foreach (var e in repository.LoadEvents(BranchId.Root))
            sha.AppendData(Encoding.UTF8.GetBytes($"{e.Tick}|{e.Sequence}|{e.Kind}|{e.Payload}\n"));
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
}
