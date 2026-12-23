using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#175: um mundo gravado de verdade pela versão com tecnologia por cidade (<c>tests/fixtures/saves/tecnologia-por-cidade.json</c>: base
/// completa no tick 24 e diff no 48, com os hashes que aquela versão gravou) abre, é convertido, segue e volta a gravar.</summary>
public class OldTechnologySaveTests
{
    private static JsonNode Save()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "tests", "fixtures", "saves", "tecnologia-por-cidade.json")))!;
    }

    private static SqliteWorldRepository Repository(WorldDbContext context, bool withDelta, string? wrongHash = null)
    {
        var save = Save();
        var repository = new SqliteWorldRepository(context);
        void Put(string tick, string hash, string block, long? baseTick) => repository.SaveSnapshotWithEvents(BranchId.Root, save[tick]!.GetValue<long>(), "",
            wrongHash ?? save[hash]!.GetValue<string>(), "", [], Convert.FromBase64String(save[block]!.GetValue<string>()), baseTick);
        Put("tick", "hash", "block", null);
        if (withDelta) Put("deltaTick", "deltaHash", "delta", save["tick"]!.GetValue<long>());
        return repository;
    }

    private static WorldDbContext Db()
    {
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite("DataSource=:memory:").Options);
        context.Database.OpenConnection();
        context.Database.Migrate();
        return context;
    }

    [Theory]
    [InlineData(false, 24)]
    [InlineData(true, 48)]
    public void A_world_saved_with_the_old_technology_opens_converted_goes_on_and_saves_again(bool withDelta, long tick)
    {
        using var context = Db();
        var runner = new PersistentWorldRunner(Repository(context, withDelta), BranchId.Root, snapshotIntervalTicks: 1);

        var world = runner.LoadLatest()!;

        Assert.Equal(tick, world.CurrentDate.TotalHours);
        Assert.Equal(PavingTechnique.Category, Assert.Single(world.Technologies).Category); // a de mobilidade ficou para trás
        Assert.True(world.PavingRules.Enabled);

        var sink = new BufferingWorldEventSink();
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink).Run(world, 48);
        runner.Snapshot(world, sink);
        var again = new PersistentWorldRunner(new SqliteWorldRepository(context), BranchId.Root, snapshotIntervalTicks: 1).LoadLatest()!;
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }

    [Fact]
    public void An_old_save_that_does_not_match_its_hash_is_still_refused()
    {
        using var context = Db();
        var runner = new PersistentWorldRunner(Repository(context, false, new string('0', 64)), BranchId.Root, snapshotIntervalTicks: 1);

        Assert.Throws<InvalidDataException>(() => runner.LoadLatest());
    }
}
