using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cultures;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#115: <c>GET /cultures</c>.</summary>
public class CultureEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public CultureEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Without_the_block_it_is_404_and_with_it_the_shape_matches_the_committed_contract()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/cultures")).StatusCode);

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        world.UseCultures(new CultureRules());
        new CultureSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

        var response = await client.GetAsync("/cultures");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shape = ApiContractTests.ShapeOf(JsonNode.Parse(await response.Content.ReadAsStringAsync()))!;
        // só a cultura nascida de uma cisão traz a origem; só o mundo de mais de uma cidade traz vizinhas
        ApiContractTests.Optional(shape["cultures"]![0]!, "parent", "number");
        ApiContractTests.Optional(shape["cultures"]![0]!, "originCity", "string");
        ApiContractTests.Optional(shape["cultures"]![0]!, "foundedAtMs", "number");
        shape["cities"]![0]!["neighbours"] = new JsonArray(new JsonObject { ["cityId"] = "string", ["distance"] = "number" });
        ApiContractTests.AssertMatchesContract("shape.cultures.json", shape);
    }

    /// <summary>A virada do ano mexe nas culturas dentro do lock do laço de tick: quem lê espera ela acabar.</summary>
    [Fact]
    public async Task It_waits_for_the_tick_loop_instead_of_reading_a_world_in_the_middle_of_a_change()
    {
        var client = _factory.CreateClient();
        await client.GetAsync("/cultures"); // servidor quente: a espera abaixo é só a do lock
        var gate = _factory.Services.GetRequiredService<LivingWorld.Api.World.SavedWorldLibrary>().Gate;
        using ManualResetEventSlim held = new(), release = new();
        var tick = Task.Factory.StartNew(() => { lock (gate) { held.Set(); release.Wait(); } }, TaskCreationOptions.LongRunning);
        held.Wait();
        var read = client.GetAsync("/cultures");
        try { Assert.NotSame(read, await Task.WhenAny(read, Task.Delay(500))); }
        finally { release.Set(); }
        await tick;
        await read;
    }
}
