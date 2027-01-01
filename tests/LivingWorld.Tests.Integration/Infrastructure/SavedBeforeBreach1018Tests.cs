using System.Globalization;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Snapshot;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#1018: um mundo com incêndio salvo pela <c>main</c> 4325aae2c, antes de arrombar ter regra (72 h de medieval, semente 1, com uma família fora da casa que queimou), abre pelo
/// caminho do jogo com o hash que ela gravou (o volátil é o que ela dá ao reabrir), e segue abrindo depois de salvo de novo.</summary>
public class SavedBeforeBreach1018Tests
{
    private const string Save = "vila-com-incendio-antes-do-arrombar";

    [Fact]
    public void A_world_with_fire_saved_before_the_new_rules_opens_with_its_hash()
    {
        string[] recorded = File.ReadAllLines(OldSaves.PathOf(Save + ".txt")); // tick, hash canônico, hash volátil, famílias à espera
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        repository.SaveSnapshotWithEvents(BranchId.Root, long.Parse(recorded[0], CultureInfo.InvariantCulture), string.Empty, recorded[1], recorded[2], [], File.ReadAllBytes(OldSaves.PathOf(Save + ".lwsnap")));

        var runner = new PersistentWorldRunner(repository, BranchId.Root, 24);
        var world = runner.LoadLatest()!; // recusa o mundo se o hash não bater
        Assert.Equal((recorded[1], recorded[2]), (WorldSnapshot.CanonicalHash(world), WorldSnapshot.VolatileHash(world)));
        Assert.Equal(int.Parse(recorded[3], CultureInfo.InvariantCulture), world.Fire!.Displaced.Count);
        Assert.Equal((60, 6), (world.FireRules!.BreachTime, world.FireRules.BreachHurt)); // a regra vale, com o de costume

        world.CurrentDate = world.CurrentDate.AddHours(1);
        runner.Snapshot(world, new BufferingWorldEventSink());
        string later = WorldSnapshot.CanonicalHash(world);
        Assert.Equal(later, WorldSnapshot.CanonicalHash(new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!));
    }

    [Fact]
    public void Only_a_scenario_that_declares_the_breach_saves_it()
    {
        Assert.DoesNotContain("Breach", System.Text.Json.JsonSerializer.Serialize(new FireRules()));
        string own = System.Text.Json.JsonSerializer.Serialize(new FireRules { BreachSeconds = 90, BreachHarm = 0 });
        Assert.Contains("\"BreachSeconds\":90", own);
        Assert.Contains("\"BreachHarm\":0", own);
        Assert.DoesNotContain("BreachTime", own);
    }
}
