using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Snapshot;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#1426: a Campina do Poente e a Noite do Berço salvas quando só havia um carro abrem pelo caminho do jogo, com o hash gravado e o carro de sempre, e continuam.</summary>
public class SavedBeforeFleet1426Tests
{
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    public void A_town_saved_with_one_car_opens_with_its_hash_and_goes_on(string id)
    {
        string scenarios = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "scenarios");
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(scenarios, "periods", id + ".json")))!.AsObject();
        var packs = root["Packs"]!.AsArray().Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", p!.ToString(), "pack.json"))).Value!).ToList();
        root.Remove("Packs");
        Assert.True(root.Remove("Home")); // o cenário de antes não pedia frota
        var made = ScenarioLoaderV2.LoadWorld(WorldPackMerger.Apply(root.ToJsonString(), packs).Value!.Json);
        Assert.True(made.IsSuccess, made.Error);
        var (world, clock) = made.Value;
        world.AssignPeriod(id);
        Assert.Equal(["car"], world.ObjectCatalog!.Home!.Haul!.Fleet);
        clock.Run(world, 6);

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        new PersistentWorldRunner(repository, BranchId.Root, 24).Snapshot(world, new BufferingWorldEventSink());

        var opened = new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!; // recusa o mundo se o hash não bater
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(opened));
        Assert.Equal(["car"], opened.ObjectCatalog!.Home!.Haul!.Fleet);
        clock.Run(opened, 72);
        Assert.All(opened.Buildings, b => Assert.Null(b.Vehicle));
        Assert.DoesNotContain("\"DamagePm\"", WorldSnapshot.Serialize(opened));
    }
}
