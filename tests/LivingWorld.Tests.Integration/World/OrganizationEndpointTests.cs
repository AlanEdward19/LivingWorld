using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Organizations;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#116: <c>GET /organizations</c> e <c>GET /organizations/{id}</c>.</summary>
public class OrganizationEndpointTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public OrganizationEndpointTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Without_the_block_it_is_404_and_with_it_the_shape_matches_the_committed_contract()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/organizations")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/organizations/1")).StatusCode);

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var type = new OrganizationType { Id = "confraria", FoundingMembers = 3, MinMembers = 1 };
        world.UseOrganizations(new OrganizationRules { Types = [type] });
        var city = world.ActiveCities().First();
        var people = world.AliveNpcIndex.Alive
            .Where(n => OrganizationMechanic.Ineligible(world, type, city.Id, null, n) is null).Take(3).ToList();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var founded = OrganizationMechanic.Found(world, ctx, type.Id, city.Id, people);
        Assert.True(founded.IsSuccess, founded.Error);
        founded.Value!.Lead(people[1].Id.Value, ctx.CurrentTick); // um líder que já saiu e o atual
        founded.Value.Lead(people[2].Id.Value, ctx.CurrentTick);

        var response = await client.GetAsync("/organizations");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shape = ApiContractTests.ShapeOf(JsonNode.Parse(await response.Content.ReadAsStringAsync()))!;
        ApiContractTests.Optional(shape[0]!, "profession", "number"); // só o tipo de um ofício só
        ApiContractTests.Optional(shape[0]!, "endedAtMs", "number"); // só a lápide
        ApiContractTests.Optional(shape[0]!["leaders"]![0]!, "untilAtMs", "number"); // só quem já saiu
        ApiContractTests.AssertMatchesContract("shape.organizations.json", shape);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/organizations/{founded.Value.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/organizations/999")).StatusCode);
    }

    /// <summary>A virada do mês mexe nos membros dentro do lock do laço de tick: quem lê espera ela acabar.</summary>
    [Theory]
    [InlineData("/organizations")]
    [InlineData("/organizations/1")]
    public async Task They_wait_for_the_tick_loop_instead_of_reading_a_world_in_the_middle_of_a_change(string route)
    {
        var client = _factory.CreateClient();
        await client.GetAsync(route); // servidor quente: a espera abaixo é só a do lock
        var gate = _factory.Services.GetRequiredService<LivingWorld.Api.World.SavedWorldLibrary>().Gate;
        using ManualResetEventSlim held = new(), release = new();
        var tick = Task.Factory.StartNew(() => { lock (gate) { held.Set(); release.Wait(); } }, TaskCreationOptions.LongRunning);
        held.Wait();
        var read = client.GetAsync(route);
        try { Assert.NotSame(read, await Task.WhenAny(read, Task.Delay(500))); }
        finally { release.Set(); }
        await tick;
        await read;
    }
}
