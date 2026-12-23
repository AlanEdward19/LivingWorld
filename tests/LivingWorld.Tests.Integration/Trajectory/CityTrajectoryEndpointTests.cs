using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Trajectory;

/// <summary>#125 fatia B: <c>GET /cities/{id}/trajectory</c> e a leitura do log que a alimenta.</summary>
public class CityTrajectoryEndpointTests
{
    private const string Token = "trajetoria-motor";

    private static WebApplicationFactory<Program> NewFactory() => new LivingWorldApiFactory().WithWebHostBuilder(b => b.ConfigureAppConfiguration(
        (_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["HISTORY_ENGINE_SCOPE_TOKEN"] = Token })));

    private static City NewCity(WorldState world, CityId? mother = null)
    {
        var city = new City(world.NextCityId(), new CellCoord(2, 2), 0, mother, AggregatePopulationPool.Empty);
        world.AddCity(city);
        return city;
    }

    [Fact]
    public async Task Truth_joins_the_saved_log_to_what_is_still_in_memory_and_belief_tells_only_what_the_city_tells()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var library = factory.Services.GetRequiredService<SavedWorldLibrary>();
        var sink = factory.Services.GetRequiredService<BufferingWorldEventSink>();
        var mother = NewCity(world);
        var city = NewCity(world, mother.Id);
        sink.Record(new WorldEvent(8, WorldEventKind.Fired, "7|1", 900_001, null, "EmploymentSystem"));
        sink.Record(new WorldEvent(9, WorldEventKind.Starvation, $"7|fome|{city.Id.Value}", 900_002, 900_001, "NpcDeath"));
        library.SaveNow(world); // a fome vai para o banco; a partida ainda espera na memória
        sink.Record(new WorldEvent(10, WorldEventKind.Emigrated, $"8|{mother.Id.Value}|{city.Id.Value}", 900_003, 900_002, "emigration"));
        var known = new Fact(world.NextFactIdAndAdvance(), 9, WorldEventKind.Death, [], city.Id, 0.9, "p");
        var secret = new Fact(world.NextFactIdAndAdvance(), 9, WorldEventKind.Homicide, [], city.Id, 0.9, "p");
        world.AddFact(known);
        world.AddFact(secret);
        CanonSlotManager.Admit(city, new ReportState(world.NextReportIdAndAdvance(), known.Id, city.Id, TransmissionMediumType.OralTradition, 0, 0.9, 9, 9), world.HistoryRules, 9);
        string hash = WorldSnapshot.CanonicalHash(world);

        var client = factory.CreateClient();
        var belief = JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory"))!;
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        var truth = JsonNode.Parse(await client.GetStringAsync($"/cities/{city.Id.Value}/trajectory?view=truth"))!;

        Assert.Equal(["Death"], belief["tales"]!.AsArray().Select(t => t!["kind"]!.GetValue<string>()));
        Assert.Null(belief["milestones"]);
        Assert.Equal(["founded", "famine", "emigration"], truth["milestones"]!.AsArray().Select(m => m!["kind"]!.GetValue<string>()));
        Assert.Equal([900_002L, 900_001L], truth["milestones"]![2]!["causes"]!.AsArray().Select(c => c!["eventId"]!.GetValue<long>()));
        Assert.Null(truth["milestones"]![0]!["eventId"]); // a cidade diz que foi fundada; nenhum evento contou
        Assert.Null(truth["tales"]);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        ApiContractTests.AssertMatchesContract("shape.city-trajectory-belief.json", ApiContractTests.ShapeOf(belief));
        truth["milestones"]!.AsArray().RemoveAt(0); // a forma é a do marco que tem causas
        var shape = ApiContractTests.ShapeOf(truth)!;
        var emptyCity = JsonNode.Parse("""{"heir?":"string","endedAtMs?":"number","daughters":[{"city":"string","foundedAtMs":"number","livesOnIn?":"string"}],"technologies":[{"category":"string","cultureId":"number","fromHere":"boolean","key":"string","passedToHeir":"boolean","usedBy":["string"]}],"founderDescendants?":"number"}""")!;
        shape.AsObject().Remove("legacy");
        shape["legacy?"] = emptyCity; // cidade viva não tem legado
        foreach (string key in new[] { "before", "after" }) ApiContractTests.Optional(shape["milestones"]![0]!, key, "null"); // indicador → número: os nomes vêm do observatório
        ApiContractTests.Optional(shape["milestones"]![0]!, "otherCity", "string");
        ApiContractTests.Optional(shape["milestones"]![0]!, "eventId", "number"); // nulo na fundação sem evento
        ApiContractTests.AssertMatchesContract("shape.city-trajectory-truth.json", shape);
    }

    [Fact]
    public async Task Truth_needs_the_engine_scope_and_bad_requests_are_told_apart()
    {
        using var factory = NewFactory();
        var city = NewCity(factory.Services.GetRequiredService<WorldHost>().Current);
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/cities/{city.Id.Value}/trajectory?view=truth")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/cities/{city.Id.Value}/trajectory?view=tudo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory")).StatusCode);
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, Token);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cities/{Guid.NewGuid()}/trajectory?view=truth")).StatusCode);
    }

    [Fact]
    public void The_log_reader_brings_the_wanted_kinds_and_their_causes_up_to_the_depth_and_nothing_else()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        WorldEvent Event(long id, WorldEventKind kind, long? cause) => new(id, kind, $"p{id}", id, cause, "s");
        repository.SaveSnapshotWithEvents(BranchId.Root, 10, "", "", "",
        [
            Event(1, WorldEventKind.Birth, null), Event(2, WorldEventKind.Birth, 1), Event(3, WorldEventKind.Fired, 2),
            Event(4, WorldEventKind.Starvation, 3), Event(5, WorldEventKind.Starvation, null), Event(6, WorldEventKind.Fired, 1),
        ]);

        IEnumerable<(long?, string)> Read(int depth) =>
            repository.LoadEventsWithCauses(BranchId.Root, [nameof(WorldEventKind.Starvation)], depth).Select(e => (e.EventId, e.Kind));

        Assert.Equal([(4, "Starvation"), (5, "Starvation")], Read(0));
        Assert.Equal([(3, "Fired"), (4, "Starvation"), (5, "Starvation")], Read(1));
        Assert.Equal([(1, "Birth"), (2, "Birth"), (3, "Fired"), (4, "Starvation"), (5, "Starvation")], Read(9));
        Assert.Empty(repository.LoadEventsWithCauses(new BranchId(7), [nameof(WorldEventKind.Starvation)], 9));
    }
}
