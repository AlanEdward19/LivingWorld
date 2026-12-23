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

namespace LivingWorld.Workers;

/// <summary>#690: abre uma linha derivada e a vive; imprime o hash da mãe e o da filha. O teste de dois processos exige os mesmos.
/// <c>dotnet &lt;dll&gt; branch-hash &lt;seed&gt; &lt;dias da mãe&gt; &lt;dia da divergência&gt; &lt;dias da filha&gt; &lt;intervenção&gt;</c>.</summary>
public static class BranchHashCommand
{
    private const int Day = 24;

    public static string Run(ulong seed, int motherDays, int divergeDay, int childDays, string intervention)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context, resetOnTickZero: false);
        var root = new BranchLine(repository, BranchId.Root);
        var (mother, _) = ScenarioRunner.Create(seed, initialPopulation: 12);
        mother.UseMultiverse(new MultiverseRules());
        Live(new PersistentWorldRunner(repository, BranchId.Root, Day, line: root), mother, motherDays);

        var line = root.Child(new BranchId(1), divergeDay * Day);
        var runner = new PersistentWorldRunner(repository, line.Branch, Day, line: line);
        var child = runner.OpenFork(intervention);
        Live(runner, child, childDays);
        return $"{WorldSnapshot.CanonicalHash(mother)};{WorldSnapshot.CanonicalHash(child)}";
    }

    private static void Live(PersistentWorldRunner runner, WorldState world, int days)
    {
        var sink = new BufferingWorldEventSink();
        runner.Run(world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink), sink, days * Day);
    }
}
