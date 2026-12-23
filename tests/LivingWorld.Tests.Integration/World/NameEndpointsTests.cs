using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#61: o que nasceu no mundo e tem nome aparece em <c>GET /names</c> e na ficha da peça; ler não muda o mundo.</summary>
public sealed class NameEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public NameEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_named_invention_is_listed_with_its_culture_and_shows_the_same_name_on_its_card()
    {
        var client = _factory.CreateClient();
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(WorldCreateEndpointsTests.FindRepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        scenario["Seed"] = 9611;
        scenario["EmergentNames"] = new JsonObject { ["Enabled"] = true };
        var created = await client.PostAsJsonAsync("/worlds/create", new { scenarioJson = scenario.ToJsonString(), name = "Nomes" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync("/names"))!.AsArray());

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var maker = world.Npcs.First(n => n.IsAlive);
        var parts = new[] { new DesignPart(PartShape.Box, 2000, 400, 200, 0, 1, 0, JointKind.Fixed, -1, 0, 0, 0) };
        var design = Design.Create(parts, maker.Id.Value, 0, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.DenominationsToWrite().Add(new Denomination($"design:{design.Id}", maker.Culture.Id, 4242, 0, maker.Id.Value));

        var named = Assert.Single(JsonNode.Parse(await client.GetStringAsync("/names"))!.AsArray())!;
        Assert.Equal(($"design:{design.Id}", maker.Culture.Id, "composed", maker.Name),
            (named["entity"]!.GetValue<string>(), named["culture"]!.GetValue<int>(), named["source"]!.GetValue<string>(), named["byName"]!.GetValue<string>()));
        string text = named["text"]!.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(text));

        var card = JsonNode.Parse(await client.GetStringAsync($"/designs/{design.Id}"))!;
        Assert.Equal((text, 0), (card["name"]?.GetValue<string>(), card["variationOf"]!.GetValue<int>())); // 0 = é uma invenção própria
        Assert.Equal(text, JsonNode.Parse(await client.GetStringAsync("/names"))![0]!["text"]!.GetValue<string>());
    }
}
