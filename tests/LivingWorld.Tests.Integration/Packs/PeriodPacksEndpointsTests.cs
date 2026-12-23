using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.World;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Packs;

/// <summary>#812: um período que já vem com pacotes ligados, do cadastro ao mundo criado.</summary>
public class PeriodPacksEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Example = "vigia-do-farol";
    private readonly LivingWorldApiFactory _factory;

    public PeriodPacksEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    private static JsonObject Scenario(ulong seed, params string[]? packs)
    {
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: seed);
        if (packs is not null) scenario["Packs"] = JsonSerializer.SerializeToNode(packs);
        return scenario;
    }

    private static Task<HttpResponseMessage> Register(HttpClient client, string id, JsonObject definition) =>
        client.PostAsJsonAsync("/periods", new { periodId = id, version = 1, periodDefinition = definition, source = "teste" });

    /// <summary>Um servidor por mundo: a mesma semente não cria dois no mesmo.</summary>
    private async Task<WorldState> Create(JsonObject scenario, string[]? packIds)
    {
        var factory = _factory.WithWebHostBuilder(_ => { });
        var client = factory.CreateClient();
        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(scenario.ToJsonString(), "Teste", PackIds: packIds));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        return factory.Services.GetRequiredService<WorldHost>().Current;
    }

    private static string Text(string body) => System.Text.RegularExpressions.Regex.Unescape(body);

    [Fact]
    public async Task The_world_of_a_period_with_packs_is_the_one_made_by_choosing_them_by_hand()
    {
        async Task<string> Hash(string[]? inPeriod, string[]? packIds) => WorldSnapshot.CanonicalHash(await Create(Scenario(81201, inPeriod), packIds));

        var world = await Create(Scenario(81201, Example), packIds: null);
        Assert.Equal([Example], world.Packs!.Select(p => p.Id));
        Assert.Contains(world.Extraordinary.Descriptors, d => d.Id == "lume-do-farol");

        string asked = WorldSnapshot.CanonicalHash(world);
        Assert.Equal(await Hash(null, [Example]), asked);
        Assert.Equal(await Hash([Example], [Example]), asked); // a escolha do jogador vale no lugar: não soma duas vezes

        string without = await Hash([Example], []); // o jogador tirou todos
        Assert.Equal(await Hash(null, null), without);
        Assert.NotEqual(asked, without);
    }

    [Fact]
    public async Task The_period_card_says_which_packs_it_brings_and_a_period_without_them_answers_as_before()
    {
        var client = _factory.CreateClient();
        var registered = await Register(client, "farol-812", Scenario(81202, Example));
        Assert.True(registered.IsSuccessStatusCode, await registered.Content.ReadAsStringAsync());

        var periods = JsonNode.Parse(await client.GetStringAsync("/periods"))!.AsArray();
        var card = periods.Single(p => (string)p!["periodId"]! == "farol-812")!["card"]!;
        Assert.Equal("""[{"id":"vigia-do-farol","name":"Vigia do Farol"}]""", card["packs"]!.ToJsonString());
        Assert.All(periods.Where(p => DefaultPeriodSeeder.PresetIds.Contains((string)p!["periodId"]!)), p => Assert.False(p!["card"]!.AsObject().ContainsKey("packs")));

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/periods/farol-812/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/worlds/start", new StartWorldRequest("farol-812", 7))).StatusCode);
    }

    [Fact]
    public async Task A_missing_or_broken_pack_is_refused_by_name_and_never_ignored()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "torto"));
            File.WriteAllText(Path.Combine(root, "torto", "pack.json"), "{");
            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            foreach (var (packs, expected) in new[]
            {
                (new[] { Example, "sumido" }, "pacote 'sumido': não encontrado"),
                (["torto"], "pacote 'torto': JSON inválido"),
                (["../fora"], "Packs: lista de ids de pacote"),
            })
            {
                var scenario = Scenario(81203, packs);
                foreach (var route in new[] { "/worlds/preview", "/worlds/create" })
                {
                    var refused = await client.PostAsJsonAsync(route, new { scenarioJson = scenario.ToJsonString(), name = "Não" });
                    Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                    Assert.Contains(expected, Text(await refused.Content.ReadAsStringAsync()));
                }
                var registered = await Register(client, "torto-812", scenario);
                Assert.Equal(HttpStatusCode.BadRequest, registered.StatusCode);
                Assert.Contains(expected, Text(await registered.Content.ReadAsStringAsync()));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>O pacote que passa nos validadores e só derruba o motor ao nascerem as pessoas também é recusa, não erro 500.</summary>
    [Fact]
    public async Task Starting_a_period_whose_pack_only_fails_in_the_world_names_the_pack()
    {
        string root = Directory.CreateTempSubdirectory("lw-packs-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "fome"));
            File.WriteAllText(Path.Combine(root, "fome", "pack.json"), """
                {"format":1,"id":"fome","version":1,"name":"Fome","replaces":["FoodResourceId"],"blocks":{"FoodResourceId":-2147483648}}
                """);
            using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("PacksDirectory", root));
            var client = factory.CreateClient();
            var village = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
            village["Packs"] = new JsonArray("fome");
            Assert.True((await Register(client, "fome-812", village)).IsSuccessStatusCode);

            var refused = await client.PostAsJsonAsync("/worlds/start", new StartWorldRequest("fome-812", 7));

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("pacote 'fome': o mundo não abre com ele", Text(await refused.Content.ReadAsStringAsync()));
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/worlds/start", new StartWorldRequest("nao-existe", 7))).StatusCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Com pacote a prévia monta o mundo inteiro, uma vez só: os locais de trabalho dele têm de ser os da planta comum.</summary>
    [Fact]
    public async Task The_preview_of_a_packed_world_puts_the_workplaces_where_the_plan_does()
    {
        var client = _factory.CreateClient();
        foreach (var period in DefaultPeriodSeeder.PresetIds.Append("sandbox-casal"))
        {
            string scenario = DefaultPeriodSeeder.DataPayloadFor(period) ?? DefaultPeriodSeeder.PayloadFor(period);
            async Task<string> Workplaces(string[] packIds)
            {
                var answer = await client.PostAsJsonAsync("/worlds/preview", new { scenarioJson = scenario, packIds });
                Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
                return JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["workplaces"]!.ToJsonString();
            }
            Assert.Equal(await Workplaces([]), await Workplaces([Example]));
        }
    }
}
