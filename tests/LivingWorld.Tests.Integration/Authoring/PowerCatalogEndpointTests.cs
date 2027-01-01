using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Creator;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LivingWorld.Tests.Integration.Authoring;

/// <summary>#1368: o catálogo e os comandos de dar e tirar, pela API, num mundo que não tem poder nenhum.</summary>
public sealed class PowerCatalogEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Flight = "voo-do-poente";
    private readonly LivingWorldApiFactory _factory;

    public PowerCatalogEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    /// <summary>Um mundo do gerador padrão, com uma cidade onde chegar.</summary>
    private static WorldState Open(WebApplicationFactory<Program> server)
    {
        string scenario = File.ReadAllText(Path.Combine(World.WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json"));
        var loaded = ScenarioLoaderV2.LoadWorld(scenario);
        Assert.True(loaded.IsSuccess, loaded.Error);
        server.Services.GetRequiredService<WorldHost>().Replace(loaded.Value.World, loaded.Value.Clock);
        return loaded.Value.World;
    }

    private static async Task<JsonNode> Body(HttpResponseMessage answer, HttpStatusCode expected = HttpStatusCode.OK)
    {
        string body = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == expected, $"{answer.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static Task<HttpResponseMessage> Command(HttpClient client, NpcId who, string verb, object body) =>
        client.PostAsJsonAsync($"/authoring/npcs/{who.Value}/extraordinary/{verb}", body);

    [Fact]
    public async Task A_power_from_a_pack_the_world_does_not_have_is_listed_given_and_taken()
    {
        var client = _factory.CreateClient();
        var world = Open(_factory);
        var who = world.Npcs.First(n => n.IsAlive).Id;

        var catalog = await Body(await client.GetAsync("/powers/catalog"));
        Assert.True((bool)catalog["mayGive"]!);
        var flight = catalog["powers"]!.AsArray().Single(p => (string)p!["id"]! == Flight)!;
        Assert.Equal("pack", (string)flight["kind"]!);
        Assert.Null(flight["parcel"]);
        Assert.Empty(catalog["has"]!.AsArray());

        await Body(await Command(client, who, "grant", new { powerId = Flight, origin = "acidente" }));
        Assert.Contains(Flight, world.CarrierOf(who)!.PowerIds);
        var known = await Body(await client.GetAsync($"/powers/catalog?npc={who.Value}"));
        Assert.Contains(Flight, known["has"]!.AsArray().Select(p => (string)p!));
        Visual.ApiContractTests.AssertMatchesContract("shape.power-catalog.json", Visual.ApiContractTests.ShapeOf(known)); // o que o cliente confere
        Assert.Contains("já tem", (string)(await Body(await Command(client, who, "grant", new { powerId = Flight, origin = "acidente" }), HttpStatusCode.BadRequest))["error"]!);
        Assert.Equal("world", (string)(await Body(await client.GetAsync("/powers/catalog")))["powers"]!.AsArray().Single(p => (string)p!["id"]! == Flight)!["kind"]!);

        Assert.Equal(HttpStatusCode.OK, (await Command(client, who, "revoke", new { powerId = Flight })).StatusCode);
        Assert.Null(world.CarrierOf(who));
    }

    [Fact]
    public async Task A_power_made_in_the_editor_enters_the_catalog_at_once()
    {
        var client = _factory.CreateClient();
        var world = Open(_factory);
        const string block = """{"Id":"Sopro morno","Source":"dom","Effects":["npc.health:+5"],"Mode":"Active","Costs":["carrier.sleep:3"],"Reliability":"Guaranteed"}""";
        (await client.PostAsJsonAsync("/creator/templates", new SaveTemplateRequest("power", "Sopro morno", block))).EnsureSuccessStatusCode();

        var mine = (await Body(await client.GetAsync("/powers/catalog")))["powers"]!.AsArray().Single(p => (string)p!["id"]! == "Sopro morno")!;
        Assert.Equal("own", (string)mine["kind"]!);
        var who = world.Npcs.First(n => n.IsAlive).Id;
        await Body(await Command(client, who, "grant", new { powerId = "Sopro morno", origin = "treino" }));
        Assert.Contains("Sopro morno", world.CarrierOf(who)!.PowerIds);
    }

    [Fact]
    public async Task A_new_character_arrives_with_the_chosen_power()
    {
        var client = _factory.CreateClient();
        var world = Open(_factory);
        var body = new { cityId = world.ActiveCities().First().Id.Value, seed = 3, powers = new[] { new { id = Flight, origin = "nascenca" } } };

        await Body(await client.PostAsJsonAsync("/players/voador/character/preview", body));
        Assert.Empty(world.ExtraordinaryCarriers);
        await Body(await client.PostAsJsonAsync("/players/voador/character", body));
        Assert.Contains(Flight, Assert.Single(world.ExtraordinaryCarriers).PowerIds);
    }

    /// <summary>#1444: os quatro níveis saem de um lugar só, e quem conduz alguém com poder lê o seu nas metas; antes de ter poder, nada aparece.</summary>
    [Fact]
    public async Task The_levels_of_mastery_are_in_the_catalog_and_in_the_goals_of_who_has_a_power()
    {
        var client = _factory.CreateClient();
        var world = Open(_factory);
        var levels = (await Body(await client.GetAsync("/powers/catalog")))["mastery"]!.AsArray().Select(l => (string)l!["name"]!).ToList();
        Assert.Equal(["Descobriu", "Controla", "Domina", "Mestre"], levels);

        await Body(await client.PostAsJsonAsync("/players/aprendiz/character", new { cityId = world.ActiveCities().First().Id.Value, seed = 3 }));
        Assert.Null((await Body(await client.GetAsync("/players/aprendiz/goals")))["power"]);
        var me = world.Npcs.Last(n => n.IsAlive && n.ControllerId is not null).Id;
        await Body(await Command(client, me, "grant", new { powerId = Flight, origin = "acidente" }));
        var power = (await Body(await client.GetAsync("/players/aprendiz/goals")))["power"]!["powers"]!.AsArray().Single(p => (string)p!["id"]! == Flight)!;
        Assert.Equal(("Descobriu", "Controla"), ((string)power["name"]!, (string)power["next"]!["name"]!));
    }

    /// <summary>Num servidor que outra máquina alcança, quem visita lê o catálogo e não dá, não tira e não chega com poder nenhum.</summary>
    [Fact]
    public async Task On_an_exposed_server_a_visitor_never_gives_a_power()
    {
        using var exposed = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required", ["ADMIN_TOKEN"] = "chave-do-teste" })));
        var visitor = exposed.CreateClient();
        var world = Open(exposed);
        var who = world.Npcs.First(n => n.IsAlive).Id;

        Assert.False((bool)(await Body(await visitor.GetAsync("/powers/catalog")))["mayGive"]!);
        await Body(await Command(visitor, who, "grant", new { powerId = Flight, origin = "acidente" }), HttpStatusCode.Unauthorized);
        await Body(await Command(visitor, who, "revoke", new { powerId = Flight }), HttpStatusCode.Unauthorized);
        var body = new { cityId = world.ActiveCities().First().Id.Value, powers = new[] { new { id = Flight, origin = "nascenca" } } };
        await Body(await visitor.PostAsJsonAsync("/players/visita/character", body), HttpStatusCode.Unauthorized);
        Assert.Empty(world.ExtraordinaryCarriers);

        var admin = exposed.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Token", "chave-do-teste");
        await Body(await Command(admin, who, "grant", new { powerId = Flight, origin = "acidente" }));
        Assert.Contains(Flight, world.CarrierOf(who)!.PowerIds);
    }

    /// <summary>#1435: com vários jogadores, o administrador diz se um personagem novo chega com poder e até que domínio; dar poder a alguém segue só dele.</summary>
    [Fact]
    public async Task The_administrator_says_up_to_which_mastery_a_visitor_arrives()
    {
        using var exposed = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required", ["ADMIN_TOKEN"] = "chave-do-teste", ["PLAYER_POWERS_MAX"] = "controla" })));
        var visitor = exposed.CreateClient();
        visitor.DefaultRequestHeaders.Authorization = new("Bearer", exposed.Services.GetRequiredService<LivingWorld.Api.Players.PlayerSessionTokens>().Create("visita").Token);
        var world = Open(exposed);
        var seen = await Body(await visitor.GetAsync("/powers/catalog"));
        Assert.Equal((false, true, "controla"), ((bool)seen["mayGive"]!, (bool)seen["mayArrive"]!, (string)seen["masteryMax"]!));

        object With(string? level) => new { cityId = world.ActiveCities().First().Id.Value, seed = 3, powers = new[] { new { id = Flight, origin = "nascenca", mastery = level } } };
        foreach (string route in new[] { "/players/visita/character/preview", "/players/visita/character" })
            Assert.Contains("“Controla”", (string)(await Body(await visitor.PostAsJsonAsync(route, With("mestre")), HttpStatusCode.Forbidden))["error"]!);
        Assert.Empty(world.ExtraordinaryCarriers);
        await Body(await visitor.PostAsJsonAsync("/players/visita/character", With("controla")));
        Assert.Equal("controla", Assert.Single(world.ExtraordinaryCarriers).Runtime!.Paths!.Single(p => p.PowerId == Flight).Known);

        var admin = exposed.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Token", "chave-do-teste");
        Assert.Equal("mestre", (string)(await Body(await admin.GetAsync("/powers/catalog")))["masteryMax"]!);
    }

    private WebApplicationFactory<Program> Exposed(string? max, Action<IWebHostBuilder>? more = null) => _factory.WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
            new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required", ["ADMIN_TOKEN"] = "chave-do-teste", ["PLAYER_POWERS_MAX"] = max }));
        more?.Invoke(b);
    });

    /// <summary>#1435: o jogo cria o personagem pelo canal, não pela rota: o teto, o nível de quem não diz e o direito de quem administra valem iguais nele.</summary>
    [Theory]
    [InlineData("controla", "controla", false, "controla")]
    [InlineData("controla", "mestre", false, null)]
    [InlineData("controla", null, false, "descobriu")]
    [InlineData(null, "descobriu", false, null)]
    [InlineData("nivel-que-nao-ha", "descobriu", false, null)]
    [InlineData(null, "mestre", true, "mestre")]
    public async Task The_player_channel_follows_the_same_ceiling(string? max, string? wanted, bool admin, string? arrives)
    {
        using var exposed = Exposed(max);
        var world = Open(exposed);
        string token = exposed.Services.GetRequiredService<LivingWorld.Api.Players.PlayerSessionTokens>().Create("visita").Token;
        var sockets = exposed.Server.CreateWebSocketClient();
        sockets.ConfigureRequest = request =>
        {
            request.Headers.Authorization = "Bearer " + token;
            if (admin) request.Headers["X-Admin-Token"] = "chave-do-teste";
        };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var socket = await sockets.ConnectAsync(new Uri(exposed.Server.BaseAddress, "/players/ws"), limit.Token);
        await socket.SendAsync(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            seq = 1,
            command = "character",
            spec = new { cityId = world.ActiveCities().First().Id.Value, seed = 3, powers = new[] { new { id = Flight, origin = "acidente", mastery = wanted } } },
        }), System.Net.WebSockets.WebSocketMessageType.Text, true, limit.Token);
        var answer = await Answer(socket, 1, limit.Token);

        if (arrives is null)
        {
            Assert.Equal((false, 403), ((bool)answer["ok"]!, (int)answer["status"]!));
            Assert.Contains("Neste servidor", (string)answer["error"]!);
            Assert.Empty(world.ExtraordinaryCarriers);
            return;
        }
        Assert.True((bool)answer["ok"]!, answer.ToJsonString());
        var path = Assert.Single(world.ExtraordinaryCarriers).Runtime!.Paths!.Single(p => p.PowerId == Flight);
        Assert.Equal(arrives, path.New ? "descobriu" : path.Known);
    }

    /// <summary>A resposta deste comando; o que o canal empurra sozinho não tem <c>seq</c>.</summary>
    private static async Task<JsonNode> Answer(System.Net.WebSockets.WebSocket socket, int seq, CancellationToken stop)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            using var text = new MemoryStream();
            System.Net.WebSockets.WebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(buffer, stop);
                text.Write(buffer, 0, part.Count);
            }
            while (!part.EndOfMessage);
            var said = JsonNode.Parse(text.ToArray())!;
            if ((int?)said["seq"] == seq) return said;
        }
    }

    /// <summary>#1435: um teto escrito errado fecha a porta, e quem administra lê no log o que pode escrever.</summary>
    [Theory]
    [InlineData("Controla!", true)]
    [InlineData("controla", false)]
    [InlineData(null, false)]
    public async Task A_ceiling_that_does_not_exist_is_told_at_start(string? max, bool told)
    {
        var said = new Said();
        using var exposed = Exposed(max, b => b.ConfigureLogging(l => l.AddProvider(said)));
        var seen = await Body(await exposed.CreateClient().GetAsync("/powers/catalog"));
        Assert.Equal(max == "controla", (bool)seen["mayArrive"]!);
        var lines = said.Lines.Where(l => l.Contains("PLAYER_POWERS_MAX")).ToList();
        if (told) Assert.Contains("descobriu, controla, domina, mestre", Assert.Single(lines));
        else Assert.Empty(lines);
    }

    private sealed class Said : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Lines.Enqueue(formatter(state, exception));
        }
        public void Dispose() { }
    }

    /// <summary>#1435: sem origem é o comando antigo, que não conhece nível: o pedido é recusado, não meio atendido.</summary>
    [Fact]
    public async Task A_mastery_without_an_origin_is_refused()
    {
        var client = _factory.CreateClient();
        var world = Open(_factory);
        var who = world.Npcs.First(n => n.IsAlive).Id;
        Assert.Contains("origin", (string)(await Body(await Command(client, who, "grant", new { powerId = Flight, mastery = "mestre" }), HttpStatusCode.BadRequest))["error"]!);
        Assert.Null(world.CarrierOf(who));
    }

    /// <summary>A prévia do criador roda sob a trava do mundo: quem não pode chegar com poder nem faz o catálogo ser lido, e a lista tem teto e não repete.</summary>
    [Fact]
    public async Task The_preview_of_a_character_refuses_powers_like_the_creation_does()
    {
        using var exposed = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required", ["ADMIN_TOKEN"] = "chave-do-teste" })));
        var visitor = exposed.CreateClient();
        visitor.DefaultRequestHeaders.Authorization = new("Bearer", exposed.Services.GetRequiredService<LivingWorld.Api.Players.PlayerSessionTokens>().Create("visita").Token);
        var world = Open(exposed);
        var city = world.ActiveCities().First().Id.Value;
        object With(params string[] powers) => new { cityId = city, seed = 3, powers = powers.Select(p => new { id = p, origin = "nascenca" }) };
        string many = string.Join(' ', Enumerable.Range(0, 2000).Select(i => $"p{i}"));

        foreach (string route in new[] { "/players/visita/character/preview", "/players/visita/character" })
        {
            await Body(await visitor.PostAsJsonAsync(route, With(Flight)), HttpStatusCode.Unauthorized);
            Assert.Contains("no máximo", (string)(await Body(await visitor.PostAsJsonAsync(route, With(many.Split(' '))), HttpStatusCode.BadRequest))["error"]!);
            Assert.Contains("duas vezes", (string)(await Body(await visitor.PostAsJsonAsync(route, With(Flight, Flight)), HttpStatusCode.BadRequest))["error"]!);
        }
        await Body(await visitor.PostAsJsonAsync("/players/visita/character/preview", With()));

        var gateway = exposed.Services.GetRequiredService<LivingWorld.Api.Players.PlayerCommandGateway>();
        JsonObject Socket(object spec) => LivingWorld.Api.Players.PlayerChannelEndpoints.Handle(gateway, "visita",
            System.Text.Json.JsonSerializer.Serialize(new { seq = 1, command = "character", spec }));
        foreach (var spec in new[] { With(Flight), With(many.Split(' ')), With(Flight, Flight) }) Assert.False((bool)Socket(spec)["ok"]!);
        Assert.Empty(world.ExtraordinaryCarriers);
        Assert.True((bool)Socket(With())["ok"]!, "sem poder ele chega");
    }
}
