using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#659 (AD-421): um mundo salvo pelo código de antes (bloco e hash gravados por ele: 5 dias de vila-pequena, semente 1, e 12 casas sem
/// posição gravada, as derivadas de quando falta terra) abre pelo caminho do jogo, que recusa o mundo se o hash canônico não bater.</summary>
public class SavedBeforeStreets659Tests
{
    [Fact]
    public void A_world_saved_before_the_street_rules_opens_with_its_hash_lots_and_doors()
    {
        string file = Path.Combine(RepoRoot(), "tests", "fixtures", "saves", "vila-pequena-antes-da-ad421");
        string[] recorded = File.ReadAllLines(file + ".txt"); // tick, hash canônico, hash volátil e uma linha por prédio
        long tick = long.Parse(recorded[0], System.Globalization.CultureInfo.InvariantCulture);
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        repository.SaveSnapshotWithEvents(BranchId.Root, tick, string.Empty, recorded[1], recorded[2], [], File.ReadAllBytes(file + ".lwsnap"));

        var runner = new PersistentWorldRunner(repository, BranchId.Root, 24);
        var world = runner.LoadLatest()!;

        Assert.Equal(recorded[1], WorldSnapshot.CanonicalHash(world));
        Assert.Equal(12, world.Buildings.Count(b => b.Position is null));
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(world));

        // salvo de novo por este código, segue com a planta com que nasceu
        world.CurrentDate = world.CurrentDate.AddHours(1);
        runner.Snapshot(world, new BufferingWorldEventSink());
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
