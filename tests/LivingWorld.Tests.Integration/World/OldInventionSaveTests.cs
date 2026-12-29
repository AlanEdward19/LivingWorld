using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Snapshot;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.World;

/// <summary>Um mundo cheio de invenções gravado de verdade pela <c>main</c> antes da carga física (#176):
/// <c>tests/fixtures/saves/invencao.json</c>, 152 designs, 128 peças, 5 lápides. A abertura confere o hash gravado, então um campo novo que
/// saia no JSON sem valer nulo recusa o mundo aqui.</summary>
public class OldInventionSaveTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_world_saved_before_the_new_fields_opens_with_its_own_hash_goes_on_and_saves_again(bool withDelta)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        var save = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "tests", "fixtures", "saves", "invencao.json")))!;
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite("DataSource=:memory:").Options);
        context.Database.OpenConnection();
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        void Put(string tick, string hash, string block, long? baseTick) => repository.SaveSnapshotWithEvents(BranchId.Root, save[tick]!.GetValue<long>(), "",
            save[hash]!.GetValue<string>(), "", [], Convert.FromBase64String(save[block]!.GetValue<string>()), baseTick);
        Put("tick", "hash", "block", null);
        if (withDelta) Put("deltaTick", "deltaHash", "delta", save["tick"]!.GetValue<long>());

        var runner = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: 1);
        var world = runner.LoadLatest()!; // recusa se o hash do que se leu não for o gravado
        Assert.Equal(save[withDelta ? "deltaHash" : "hash"]!.GetValue<string>(), OldSaves.HashBeforeConversion(world)); // e o aberto não ganhou nem perdeu nada (#175)

        Assert.NotEmpty(world.Invention!.Items);
        Assert.Null(world.InventionRules!.Cargo);
        var sink = new BufferingWorldEventSink();
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink).Run(world, 48);
        runner.Snapshot(world, sink);
        var again = new PersistentWorldRunner(repository, BranchId.Root, snapshotIntervalTicks: 1).LoadLatest()!;
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }
}
