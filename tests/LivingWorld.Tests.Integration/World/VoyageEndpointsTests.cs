using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#1179: as viagens a caminho e as ordens dadas a elas, de ponta a ponta: só quem administra lê e manda.</summary>
public sealed class VoyageEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private const string Url = "/admin/cosmos/voyages";
    private readonly LivingWorldApiFactory _factory;

    public VoyageEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Who_administers_sees_the_voyages_and_changes_one()
    {
        var player = _factory.CreateClient();
        var scenario = WorldCreateEndpointsTests.FullValidScenario(seed: 1179);
        var menu = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "cosmos", "menu.json")))!;
        scenario["Cosmos"] = menu["Cosmos"]!.DeepClone();
        scenario["Cosmos"]!["Seed"] = MenuSkies.FirstSeed("vila-pequena", "alguém já a caminho no instante 0", sky => sky.Events.Underway(0).Count > 0); // o primeiro universo com gente já a caminho
        var created = await player.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Viagens" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await player.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await player.PostAsJsonAsync($"{Url}/x/orders", new { kind = "refuel" })).StatusCode);

        var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Token", LivingWorldApiFactory.AdminToken);
        var answer = JsonNode.Parse(await admin.GetStringAsync(Url))!;
        var voyages = answer["voyages"]!.AsArray();
        Assert.NotEmpty(voyages);
        ApiContractTests.AssertMatchesContract("shape.admin-cosmos-voyages.json", ContractShapes.Of(answer));
        long now = answer["timeMs"]!.GetValue<long>();
        foreach (var v in voyages)
        {
            Assert.InRange(v!["chance"]!.GetValue<double>(), 0, 1);
            Assert.All(v["moments"]!.AsArray(), m => Assert.True(m!["atMs"]!.GetValue<long>() <= now)); // o que ainda não houve não se diz
        }

        string id = voyages[^1]!["id"]!.GetValue<string>();
        async Task<HttpResponseMessage> Order(string voyage, object body) => await admin.PostAsJsonAsync($"{Url}/{voyage}/orders", body);
        var stopped = JsonNode.Parse(await (await Order(id, new { kind = "prevent" })).Content.ReadAsStringAsync())!;
        Assert.Equal((0, "adrift"), (stopped["voyage"]!["chance"]!.GetValue<double>(), stopped["voyage"]!["status"]!.GetValue<string>()));
        Assert.Null(stopped["voyage"]!["etaMs"]);
        var saved = JsonNode.Parse(await (await Order(id, new { kind = "ensure" })).Content.ReadAsStringAsync())!;
        Assert.Equal((0, 1), (saved["chanceBefore"]!.GetValue<double>(), saved["voyage"]!["chance"]!.GetValue<double>()));
        Assert.Equal(["prevent", "ensure"], saved["voyage"]!["moments"]!.AsArray().Where(m => m!["kind"]!.GetValue<string>() == "ordered").Select(m => m!["what"]!.GetValue<string>()));

        Assert.Equal(HttpStatusCode.NotFound, (await Order("nobody", new { kind = "refuel" })).StatusCode);
        var bad = await Order(id, new { kind = "fault", hazard = "nope" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("hazard", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await Order(id, new { kind = "explode" })).StatusCode);
    }

    [Fact]
    public async Task A_world_without_the_block_answers_404()
    {
        using var factory = new LivingWorldApiFactory();
        var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Token", LivingWorldApiFactory.AdminToken);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Url)).StatusCode);
    }
}
