using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>Forma congelada de <c>/cultures/{id}/technologies</c> (#59 fatia G). Factory própria: semeia um design vivo e uma lápide.</summary>
public class TechnologyContractTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public TechnologyContractTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Culture_technologies_shape_matches_the_committed_contract()
    {
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.Household is not null);
        var design = Design.Create([new DesignPart(PartShape.Box, 3000, 800, 400, 40, 1, 0, JointKind.Fixed, -1, 0, 0, 0)], npc.Id.Value, 50, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(design);
        world.Invention.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 50));
        var gone = Design.Create([new DesignPart(PartShape.Box, 2000, 800, 400, 40, 1, 0, JointKind.Fixed, -1, 0, 0, 0)], npc.Id.Value, 60, 0, 0, DesignOrigin.Invented);
        world.Invention.AddDesign(gone);
        LivingWorld.Simulation.Invention.InventionIntake.BuryIfLost(world, gone.Id, 70, npc.Id.Value); // a lápide traz lostAtMs

        var response = await _factory.CreateClient().GetAsync($"/cultures/{npc.Culture.Id}/technologies?fromMs=0");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shape = ApiContractTests.ShapeOf(JsonNode.Parse(await response.Content.ReadAsStringAsync()))!;
        ApiContractTests.Optional(shape[0]!, "lostAtMs", "number"); // só a lápide
        ApiContractTests.AssertMatchesContract("shape.culture-technologies.json", shape);
    }
}
