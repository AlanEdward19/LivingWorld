using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.World;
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
using LivingWorld.Tests.Integration.World;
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
        var bodies = await Get("/admin/bodies"); // #615: onde o motor tem cada um

        Assert.Equal(world.CurrentDate.TotalMilliseconds, bodies["atMs"]!.GetValue<long>());
        Assert.Equal(world.Npcs.Count(n => n.IsAlive), bodies["bodies"]!.AsArray().Count);
        Assert.Equal(fact.Id.Value, events["items"]![0]!["id"]!.GetValue<long>());
        Assert.True(detail["divergent"]!.GetValue<bool>());
        Assert.Equal(2, detail["documents"]!.AsArray().Count);
        Assert.Contains(truth["items"]!.AsArray(), f => f!["id"]!.GetValue<long>() == fact.Id.Value);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

        var audit = await client.GetFromJsonAsync<List<AdminAuditRecord>>("/admin/audit");
        Assert.Equal(["entities", "events", "event", "history.truth", "bodies"], audit!.Where(a => a.Actor == "leitora").Select(a => a.Action));
        Assert.Contains(audit!, a => a.Action == "event" && a.Target == $"{fact.Id.Value}" && a.Detail == "hits=2");

        var page = ApiContractTests.ShapeOf(entities)!;
        ApiContractTests.Optional(page["items"]![0]!, "label", "string"); // só pessoa e cidade têm nome
        ApiContractTests.Optional(page["items"]![0]!, "bornAtMs", "number");
        ApiContractTests.Optional(page, "next", "string"); // ausente na última página
        ApiContractTests.AssertMatchesContract("shape.admin-entities.json", page);
        var facts = ApiContractTests.ShapeOf(events)!;
        ApiContractTests.Optional(facts, "next", "string");
        ApiContractTests.Optional(facts["items"]![0]!, "location", "string");
        ApiContractTests.AssertMatchesContract("shape.admin-events.json", facts);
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
        foreach (string route in new[] { "/admin/entities?kind=planeta&q=a", "/admin/entities", "/admin/entities?kind=npc&take=0", "/admin/events?take=501",
            "/admin/events?after=999999999", "/admin/history/truth?take=5001", "/admin/entities?kind=npc&after=npc:x" })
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

    /// <summary>A issue chama o tipo de <c>technology</c>; o índice, de técnica. Os dois respondem o mesmo.</summary>
    [Fact]
    public async Task Technology_is_another_name_for_technique()
    {
        using var factory = NewFactory();
        var client = Client(factory);
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        world.AddTechnology(new Domain.Emergence.Technology(
            world.Npcs[0].Culture, "passo", new Domain.Emergence.TechnologyVector([1, 2, 3]), 5, world.Cities[0].Id, null, []));

        string asked = await client.GetStringAsync("/admin/entities?kind=Technology");
        Assert.Equal(1, JsonNode.Parse(asked)!["total"]!.GetValue<int>());
        Assert.Equal(await client.GetStringAsync("/admin/entities?kind=technique"), asked);
    }

    /// <summary>O mundo criado pelo jogador publica as crônicas no mesmo lugar em que o console as lê, e a Verdade respeita <c>fromMs</c>.</summary>
    [Theory]
    [InlineData("/worlds/create")]
    [InlineData("/worlds/create/async")] // a que o cliente usa primeiro
    public async Task The_chronicle_of_a_world_created_by_the_player_shows_in_the_event(string route)
    {
        using var factory = NewFactory();
        var client = Client(factory);
        var created = await client.PostAsJsonAsync(route,
            new CreateWorldRequest(WorldCreateEndpointsTests.FullValidScenario(62_062).ToJsonString(), "Crônicas"));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        if (created.StatusCode == HttpStatusCode.Accepted)
        {
            string url = (string)JsonNode.Parse(await created.Content.ReadAsStringAsync())!["statusUrl"]!;
            JsonNode job;
            while (!(bool)(job = JsonNode.Parse(await client.GetStringAsync(url))!)["done"]!) await Task.Delay(50);
            Assert.False((bool)job["failed"]!, job.ToJsonString());
        }
        var host = factory.Services.GetRequiredService<WorldHost>();
        var world = host.Current;
        var fact = new Fact(world.NextFactIdAndAdvance(), world.CurrentDate.TotalHours, WorldEventKind.Death, [], world.ActiveCities().First().Id, 99, "marcante");
        world.AddFact(fact);
        lock (factory.Services.GetRequiredService<SavedWorldLibrary>().Gate) host.Clock.Run(world, 2 * world.Calendar.HoursPerMonth);

        var detail = JsonNode.Parse(await client.GetStringAsync($"/admin/events/{fact.Id.Value}"))!;
        Assert.Contains(detail["documents"]!.AsArray(), d => d!["type"]!.GetValue<string>() == "chronicle");

        async Task<IEnumerable<long>> From(long tick) => JsonNode.Parse(await client.GetStringAsync(
            $"/admin/history/truth?fromMs={WorldMillis.PerHour * tick}&take=5000"))!["items"]!.AsArray().Select(f => f!["id"]!.GetValue<long>());
        Assert.Contains(fact.Id.Value, await From(fact.Tick));
        Assert.DoesNotContain(fact.Id.Value, await From(fact.Tick + 1));
    }

    /// <summary>Quem lê a história espera o tick acabar: com a trava tomada, a resposta não sai.</summary>
    [Theory]
    [InlineData("/history/truth")]
    [InlineData("/narratives/chronicles?periodStart=0&periodEnd=100")]
    [InlineData("/admin/history/truth")]
    [InlineData("/admin/search?kind=name&q=a")]
    [InlineData("/narratives/biographies/{npc}")]
    [InlineData("/narratives/reports")]
    [InlineData("/history/beliefs?communityId={city}")]
    public async Task History_is_never_read_in_the_middle_of_a_tick(string route)
    {
        using var factory = NewFactory();
        var client = Client(factory);
        client.DefaultRequestHeaders.Add(HistoryEndpoints.ScopeHeader, EngineToken);
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        route = route.Replace("{npc}", $"{world.Npcs[0].Id.Value}", StringComparison.Ordinal).Replace("{city}", $"{world.Cities[0].Id.Value}", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(route)).StatusCode); // aquecida: o que falta esperar é só a trava
        object gate = factory.Services.GetRequiredService<SavedWorldLibrary>().Gate;
        var held = new TaskCompletionSource();
        using var release = new ManualResetEventSlim();
        var ticking = Task.Factory.StartNew(() => { lock (gate) { held.SetResult(); release.Wait(); } }, TaskCreationOptions.LongRunning);
        await held.Task;
        var reading = Task.Run(() => client.GetAsync(route));
        bool early = await Task.WhenAny(reading, Task.Delay(700)) == reading;
        release.Set();
        await ticking;
        Assert.False(early, $"{route} respondeu no meio do tick");
        Assert.Equal(HttpStatusCode.OK, (await reading).StatusCode);
    }
}
