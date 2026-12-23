using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Narrative;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Admin;

/// <summary>#62: as leituras do console por HTTP: token, auditoria, forma do contrato e mundo intacto.</summary>
public class AdminReadTests
{
    private const string Token = "leitura-admin", EngineToken = "leitura-motor";

    private static WebApplicationFactory<Program> NewFactory() => new LivingWorldApiFactory()
        .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ADMIN_TOKEN"] = Token, ["HISTORY_ENGINE_SCOPE_TOKEN"] = EngineToken })));

    private static HttpClient Client(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(AdminEndpoints.TokenHeader, Token);
        client.DefaultRequestHeaders.Add(AdminEndpoints.ActorHeader, "leitora");
        return client;
    }

    /// <summary>Um fato que duas cidades contam de jeitos diferentes.</summary>
    private static Fact Disputed(WorldState world)
    {
        var fact = new Fact(world.NextFactIdAndAdvance(), 3, WorldEventKind.Death, [world.Npcs[0].Id, world.Npcs[1].Id], null, 1.5, "disputado");
        world.AddFact(fact);
        foreach (int hops in new[] { 0, 40 })
        {
            var city = new City(world.NextCityId(), new CellCoord(2, 2), 0, null, AggregatePopulationPool.Empty);
            world.AddCity(city);
            CanonSlotManager.Admit(city, new ReportState(world.NextReportIdAndAdvance(), fact.Id, city.Id, TransmissionMediumType.OralTradition, hops, 0.9, 3, 3), world.HistoryRules, 3);
        }
        return fact;
    }

    [Fact]
    public async Task Every_read_answers_the_admin_is_audited_and_leaves_the_world_as_it_was()
    {
        using var factory = NewFactory();
        var client = Client(factory);
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var fact = Disputed(world);
        string hash = WorldSnapshot.CanonicalHash(world);

        async Task<JsonNode> Get(string route)
        {
            var response = await client.GetAsync(route);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{route}: {response.StatusCode}");
            return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        }

        var entities = await Get($"/admin/entities?kind=npc&q={world.Npcs[0].Id.Value}&take=1");
        var events = await Get("/admin/events?minSignificance=1.2&fromMs=0&take=5");
        var detail = await Get($"/admin/events/{fact.Id.Value}");
        var truth = await Get("/admin/history/truth?fromMs=0");

        Assert.Equal(fact.Id.Value, events[0]!["id"]!.GetValue<long>());
        Assert.True(detail["divergent"]!.GetValue<bool>());
        Assert.Equal(2, detail["documents"]!.AsArray().Count);
        Assert.Contains(truth.AsArray(), f => f!["id"]!.GetValue<long>() == fact.Id.Value);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        var audit = await client.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit");
        Assert.Equal(["entities", "events", "event", "history.truth"], audit!.Where(a => a.Actor == "leitora").Select(a => a.Action));
        Assert.Contains(audit!, a => a.Action == "event" && a.Target == $"{fact.Id.Value}" && a.Detail == "hits=2");

        var page = ApiContractTests.ShapeOf(entities)!;
        ApiContractTests.Optional(page["items"]![0]!, "label", "string"); // só pessoa e cidade têm nome
        ApiContractTests.Optional(page["items"]![0]!, "bornAtMs", "number");
        ApiContractTests.AssertMatchesContract("shape.admin-entities.json", page);
        var one = ApiContractTests.ShapeOf(detail)!;
        ApiContractTests.Optional(one["fact"]!, "location", "string");
        foreach (var (key, type) in new[] { ("community", "string"), ("medium", "string"), ("toldAtMs", "number"), ("toldMagnitude", "number"), ("version", "number") })
            ApiContractTests.Optional(one["documents"]![0]!, key, type); // a crônica não tem meio nem versão própria
        ApiContractTests.AssertMatchesContract("shape.admin-event.json", one);
    }

    [Fact]
    public async Task What_cannot_be_answered_says_why_and_leaves_no_audit_line()
    {
        using var factory = NewFactory();
        var client = Client(factory);
        foreach (string route in new[] { "/admin/entities?kind=planeta&q=a", "/admin/entities", "/admin/entities?kind=npc&take=0", "/admin/events?take=501" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/events/999999999")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit"))!);
    }

    /// <summary>As duas portas da Verdade não se abrem uma com a chave da outra, e a rota do jogo segue contando só a crença.</summary>
    [Fact]
    public async Task The_admin_token_opens_only_the_admin_truth_and_the_engine_token_only_the_engine_one()
    {
        using var factory = NewFactory();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        var fact = new Fact(world.NextFactIdAndAdvance(), 3, WorldEventKind.Death, [], world.ActiveCities().First().Id, 0.9, "ninguém-sabe");
        world.AddFact(fact);
        var admin = Client(factory);
        var engine = factory.CreateClient();
        engine.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, EngineToken);
        engine.DefaultRequestHeaders.Add(AdminEndpoints.TokenHeader, EngineToken);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/history/truth")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/history/truth")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await engine.GetAsync("/admin/history/truth")).StatusCode);
        Assert.DoesNotContain("ninguém-sabe", await admin.GetStringAsync($"/history/beliefs?communityId={fact.Location!.Value.Value}"));
    }
}
