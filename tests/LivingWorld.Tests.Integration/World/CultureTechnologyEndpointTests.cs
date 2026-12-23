using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#175: <c>GET /cultures/{id}/technologies</c>.</summary>
public class CultureTechnologyEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public CultureTechnologyEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState World()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<WorldHost>().Current;
    }

    [Fact]
    public async Task Known_culture_returns_the_designs_it_has_and_who_knows_them()
    {
        var world = World();
        var npc = world.Npcs.First(n => n.Household is not null);
        var design = Design.Create([new DesignPart(PartShape.Box, 3000, 800, 400, 40, 1, 0, JointKind.Fixed, -1, 0, 0, 0)], npc.Id.Value, 50, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 50));

        var response = await _factory.CreateClient().GetAsync($"/cultures/{npc.Culture.Id}/technologies?fromMs=0");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();
        var view = Assert.Single(body, v => v!["designId"]!.GetValue<int>() == design.Id)!;
        Assert.Equal((1, "crossing", false), (view["knowers"]!.GetValue<int>(), view["function"]!.GetValue<string>(), view["lost"]!.GetValue<bool>()));
        Assert.Equal(50 * 3_600_000L, view["discoveredAtMs"]!.GetValue<long>());

        var later = JsonNode.Parse(await _factory.CreateClient().GetStringAsync($"/cultures/{npc.Culture.Id}/technologies?fromMs={51 * 3_600_000L}"))!.AsArray();
        Assert.DoesNotContain(later, v => v!["designId"]!.GetValue<int>() == design.Id);
    }

    [Fact]
    public async Task Unknown_culture_is_404()
    {
        var response = await _factory.CreateClient().GetAsync("/cultures/987654/technologies");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
