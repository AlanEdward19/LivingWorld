using System.Net;
using System.Net.Http.Json;
using LivingWorld.Domain.Press;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Press;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#1566: <c>GET /players/{id}/press</c> só existe para quem controla um corpo num mundo com jornal (bloco <c>Press</c>); com ele, traz a edição, e ler é <c>interact</c>.</summary>
public class PlayerPressEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public PlayerPressEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task The_newspaper_needs_a_body_and_a_world_that_has_one()
    {
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/sem-corpo/press")).StatusCode);

        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc.Id.Value}/incarnate", new { playerId = "leitor" })).StatusCode);
        var none = await client.GetAsync("/players/leitor/press");
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Contains("sem jornal", await none.Content.ReadAsStringAsync());

        world.UsePress(new PressRules { Outlets = [new PressOutlet("gazeta", "Gazeta") { Voice = true }] });
        world.Press!.Desks.Add(new PressDesk { Outlet = "gazeta", City = npc.City.Value, No = 1, Editions = { new PressEdition { No = 1, Articles = { new PressArticle { Id = 1, Topic = "wedding", Who = "Ana", City = npc.City.Value } } } } });
        string page = await client.GetStringAsync("/players/leitor/press");
        Assert.Contains("\"Gazeta\"", page);
        Assert.Contains("titleEn", page);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/players/leitor/interact", new { kind = "press", id = 1, verb = "read:gazeta" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/players/leitor/interact", new { kind = "press", id = 9, verb = "read:gazeta" })).StatusCode);
        await client.PostAsync("/players/leitor/logout", null);
    }
}
