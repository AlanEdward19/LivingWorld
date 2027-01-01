using System.Net;
using System.Net.Http.Json;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#1366: <c>GET /players/{id}/phone</c> só existe para quem controla um corpo num mundo com celular (bloco <c>Phone</c>); sem isso é 404, e o verbo do celular é recusado.</summary>
public class PlayerPhoneEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public PlayerPhoneEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task The_phone_needs_a_body_and_a_world_that_has_it()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/phone")).StatusCode);

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc.Id.Value}/incarnate", new { playerId = "fone" })).StatusCode);
        var phone = await client.GetAsync("/players/fone/phone");
        Assert.Equal(HttpStatusCode.NotFound, phone.StatusCode); // o mundo padrão, medieval, não tem celular
        Assert.Contains("sem celular", await phone.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/players/fone/interact", new { kind = "phone", id = 0, verb = "search" })).StatusCode);
        await client.PostAsync("/players/fone/logout", null);
    }
}
