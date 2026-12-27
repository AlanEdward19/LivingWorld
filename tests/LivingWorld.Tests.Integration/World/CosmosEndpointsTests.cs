using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#688: as rotas <c>/cosmos/*</c> de ponta a ponta: o mundo nasce do cenário com o bloco do Sistema Solar e o cliente lê.</summary>
public sealed class CosmosEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public CosmosEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    private async Task<HttpClient> SolarClient()
    {
        var client = _factory.CreateClient();
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 688);
        var solar = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "cosmos", "solar.json")))!;
        scenario["Climate"] = solar["Climate"]!.DeepClone();
        scenario["Cosmos"] = solar["Cosmos"]!.DeepClone();
        if (_factory.Services.GetRequiredService<WorldHost>().Current.Cosmos is null)
        {
            var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Sol" });
            Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        }
        return client;
    }

    private static async Task<JsonNode> Get(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    [Fact]
    public async Task A_world_without_the_block_answers_404()
    {
        using var factory = new LivingWorldApiFactory();
        var client = factory.CreateClient();
        foreach (string url in new[] { "/cosmos/universe", "/cosmos/systems", "/cosmos/systems/home", "/cosmos/events" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Universe_sector_and_system_have_the_agreed_shape_and_link_to_each_other()
    {
        var client = await SolarClient();
        var universe = await Get(client, "/cosmos/universe");
        string home = universe["home"]!["systemId"]!.GetValue<string>(), world = universe["home"]!["bodyId"]!.GetValue<string>();

        var sector = await Get(client, "/cosmos/systems?r=1");
        Assert.False(sector["truncated"]!.GetValue<bool>());
        var ids = sector["systems"]!.AsArray().Select(s => s!["id"]!.GetValue<string>()).ToList();
        Assert.Contains(home, ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());

        // toda estrela da lista abre pelo id, com a mesma estrela dentro
        var other = sector["systems"]!.AsArray().First(s => s!["id"]!.GetValue<string>() != home)!;
        var opened = await Get(client, $"/cosmos/systems/{other["id"]!.GetValue<string>()}");
        Assert.Equal(other["mass"]!.ToJsonString(), opened["star"]!["mass"]!.ToJsonString());
        Assert.Equal(other["pos"]!.ToJsonString(), opened["star"]!["pos"]!.ToJsonString());

        var system = await Get(client, $"/cosmos/systems/{home}");
        var earth = system["bodies"]!.AsArray().Single(b => b!["id"]!.GetValue<string>() == world)!;
        Assert.InRange(earth["gravity"]!.GetValue<double>(), 9.72, 9.92);
        // a conta do cliente (docs/domain/cosmos.md) dá a mesma posição que a do motor
        var orbit = new KeplerOrbit(earth["a"]!.GetValue<double>(), earth["e"]!.GetValue<double>(), earth["i"]!.GetValue<double>(),
            earth["node"]!.GetValue<double>(), earth["peri"]!.GetValue<double>(), earth["m0"]!.GetValue<double>(), earth["periodMs"]!.GetValue<long>(),
            earth["nodePeriodMs"]!.GetValue<long>(), earth["apsisPeriodMs"]!.GetValue<long>());
        var cosmos = _factory.Services.GetRequiredService<WorldHost>().Current.Cosmos!;
        Assert.Equal(cosmos.Home.PositionKm(cosmos.World, 12_345_678_901), orbit.PositionKm(12_345_678_901));

        // a forma congelada: o sistema de casa junto com o buraco negro central (os dois lados de cada campo opcional)
        ApiContractTests.AssertMatchesContract("shape.cosmos-universe.json", ContractShapes.Of(universe));
        ApiContractTests.AssertMatchesContract("shape.cosmos-systems.json", ContractShapes.Of(sector));
        ApiContractTests.AssertMatchesContract("shape.cosmos-system.json",
            ContractShapes.Merge(ContractShapes.Of(system), ContractShapes.Of(await Get(client, "/cosmos/systems/core"))));
    }

    [Theory]
    [InlineData("/cosmos/systems/nao-existe", HttpStatusCode.NotFound)]
    [InlineData("/cosmos/systems/0.0.0.999999", HttpStatusCode.NotFound)]
    [InlineData("/cosmos/systems?r=99", HttpStatusCode.BadRequest)]
    [InlineData("/cosmos/systems?sx=9999999", HttpStatusCode.BadRequest)]
    public async Task Bad_requests_are_refused(string url, HttpStatusCode expected) =>
        Assert.Equal(expected, (await (await SolarClient()).GetAsync(url)).StatusCode);

    [Fact]
    public async Task The_core_is_a_black_hole_with_horizon_and_lens()
    {
        var core = await Get(await SolarClient(), "/cosmos/systems/core");
        Assert.Equal("blackHole", core["star"]!["kind"]!.GetValue<string>());
        // Sagitário A*: 4,15 milhões de sóis → horizonte de ~12,3 milhões de km
        Assert.InRange(core["blackHole"]!["horizonKm"]!.GetValue<double>(), 12.1e6, 12.4e6);
        Assert.Empty(core["bodies"]!.AsArray());
    }

    [Fact]
    public async Task A_scenario_with_a_bad_cosmos_field_is_refused_with_the_path()
    {
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 689);
        scenario["Cosmos"] = new JsonObject { ["Planets"] = new JsonObject { ["Albedo"] = 7 } };
        var response = await _factory.CreateClient().PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Cosmos.Planets.Albedo", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Events_answer_a_window_with_the_agreed_shape_and_refuse_a_bad_one()
    {
        var client = await SolarClient();
        // o eclipse total de 8/4/2024, 8.864 dias depois do instante 0
        long day = 86_400_000, from = 8_860 * day;
        var answer = await Get(client, $"/cosmos/events?fromMs={from}&toMs={from + 10 * day}&kinds=solarEclipse");
        var eclipse = Assert.Single(answer["events"]!.AsArray())!;
        Assert.Equal("solarEclipse", eclipse["kind"]!.GetValue<string>());
        Assert.Equal("home_world", eclipse["bodyId"]!.GetValue<string>());
        Assert.Equal("total", eclipse["data"]!["type"]!.GetValue<string>());
        ApiContractTests.AssertMatchesContract("shape.cosmos-events.json", ContractShapes.Of(answer));

        Assert.NotEmpty((await Get(client, "/cosmos/events"))["events"]!.AsArray()); // sem janela, o próximo ano
        // #904: a queda diz tamanho e de onde vem; o que não vale fica fora do JSON
        foreach (var fall in (await Get(client, $"/cosmos/events?fromMs=0&toMs={3650 * day / 10}&kinds=impact,fall,arrival"))["events"]!.AsArray())
        {
            Assert.InRange(fall!["data"]!["entryAzimuthDeg"]!.GetValue<double>(), 0, 360);
            Assert.InRange(fall["data"]!["entryAltitudeDeg"]!.GetValue<double>(), 0, 90);
            Assert.False(fall["data"]!.AsObject().ContainsKey("leavingId"));
        }
        foreach (string bad in new[] { "fromMs=-1", $"fromMs=0&toMs={4000 * day}", "fromMs=10&toMs=10", "kinds=party" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/cosmos/events?" + bad)).StatusCode);
    }
}
