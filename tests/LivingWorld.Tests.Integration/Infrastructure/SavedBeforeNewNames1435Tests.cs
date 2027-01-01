using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#1435: o mundo salvo com os nomes de antes abre pelo caminho do jogo com o hash gravado, guarda os nomes dele e continua.</summary>
public class SavedBeforeNewNames1435Tests
{
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    public void A_world_saved_with_the_old_names_opens_with_its_hash_and_keeps_them(string id)
    {
        string scenarios = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "scenarios");
        string before = File.ReadAllText(Path.Combine(scenarios, "periods", id + ".json")).Replace("Miudópolis", "Campina do Poente").Replace("Megalópolis", "Prumo");
        var root = JsonNode.Parse(before)!.AsObject();
        var packs = root["Packs"]!.AsArray().Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", p!.ToString(), "pack.json")).Replace("Kriptar", "Poente")).Value!).ToList();
        root.Remove("Packs");
        var made = ScenarioLoaderV2.LoadWorld(WorldPackMerger.Apply(root.ToJsonString(), packs).Value!.Json);
        Assert.True(made.IsSuccess, made.Error);
        var (world, clock) = made.Value;
        world.AssignPeriod(id);
        clock.Run(world, 6);

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(world, new BufferingWorldEventSink());

        var opened = new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!; // recusa o mundo se o hash não bater
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));
        Assert.Contains(opened.Cities, c => c.Name == "Campina do Poente");
        Assert.Contains(opened.Cities, c => c.Name == "Prumo");
        clock.Run(opened, 24);
        Assert.DoesNotContain(opened.Cities, c => c.Name is "Miudópolis" or "Megalópolis");
    }
}
