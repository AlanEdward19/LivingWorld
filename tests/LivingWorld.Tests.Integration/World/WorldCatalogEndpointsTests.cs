using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#96: um mundo criado com ofício e habilidade próprios os mostra em <c>GET /world/catalog</c>; dado errado volta 400 com o campo.</summary>
public sealed class WorldCatalogEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public WorldCatalogEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    private static JsonObject Scenario(ulong seed)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        json["Seed"] = seed;
        json["ProfessionIds"]!.AsArray().Add(9);
        json["LocationTypeByProfession"]!["9"] = 2;
        json["WageByProfession"]!["9"] = 100;
        json["Dynamics"]!["ProfessionBiases"]!.AsArray().Add(new JsonObject { ["ProfessionId"] = 9, ["Weight"] = 1.0, ["Name"] = "Oleiro", ["NameFemale"] = "Oleira", ["SkillId"] = 21 });
        json["Dynamics"]!["SkillBiases"] = new JsonArray(new JsonObject { ["SkillId"] = 21, ["Weight"] = 1.0, ["Name"] = "Olaria", ["LearnRate"] = 1.5 });
        json["EmergentTrades"] = new JsonObject { ["Enabled"] = true };
        return json;
    }

    [Fact]
    public async Task The_open_world_lists_its_own_trades_and_says_that_others_can_be_born()
    {
        var client = _factory.CreateClient();
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = Scenario(9601).ToJsonString(), name = "Olaria" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());

        var catalog = JsonNode.Parse(await client.GetStringAsync("/world/catalog"))!;
        Assert.True(catalog["tradesCanEmerge"]!.GetValue<bool>());
        var potter = catalog["professions"]!.AsArray().Single(p => p!["id"]!.GetValue<int>() == 9)!;
        Assert.Equal(("Oleiro", "Oleira", "authored", 21, 100),
            (potter["name"]!.GetValue<string>(), potter["nameFemale"]!.GetValue<string>(), potter["origin"]!.GetValue<string>(), potter["skillId"]!.GetValue<int>(), potter["wage"]!.GetValue<int>()));
        var skill = catalog["skills"]!.AsArray().Single(s => s!["id"]!.GetValue<int>() == 21)!;
        Assert.Equal(("Olaria", 1.5), (skill["name"]!.GetValue<string>(), skill["learnRate"]!.GetValue<double>()));
    }

    [Theory]
    [InlineData("skill", "Dynamics.ProfessionBiases[].SkillId")]
    [InlineData("rate", "Dynamics.SkillBiases[].LearnRate")]
    [InlineData("block", "EmergentTrades.MinPractitioners")]
    public async Task What_the_editor_got_wrong_comes_back_naming_the_field(string wrong, string field)
    {
        var json = Scenario(9602);
        if (wrong == "skill") json["Dynamics"]!["ProfessionBiases"]!.AsArray()[^1]!["SkillId"] = 77;
        if (wrong == "rate") json["Dynamics"]!["SkillBiases"]![0]!["LearnRate"] = 50;
        if (wrong == "block") json["EmergentTrades"] = new JsonObject { ["MinPractitioners"] = 0 };
        var response = await _factory.CreateClient().PostAsJsonAsync("/worlds/create", new { scenarioJson = json.ToJsonString(), name = "Errado" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync());
    }
}
