using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>Formas congeladas de <c>/players/*</c> que o HUD do cliente Godot interpreta (#59 fatia D). Factory própria:
/// encarnar e sair mexe no NPC controlado do mundo.</summary>
public class PlayerContractTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public PlayerContractTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Incarnate_action_and_logout_shapes_match_the_committed_contracts()
    {
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        long npcId = world.Npcs.First(n => n.IsAlive).Id.Value;
        var client = _factory.CreateClient();

        var incarnate = await client.PostAsJsonAsync($"/players/{npcId}/incarnate", new { playerId = "contrato" });
        Assert.Equal(HttpStatusCode.OK, incarnate.StatusCode);
        ApiContractTests.AssertMatchesContract("shape.player-incarnate.json", ApiContractTests.ShapeOf(JsonNode.Parse(await incarnate.Content.ReadAsStringAsync())));

        var action = await client.PostAsJsonAsync("/players/contrato/action", new { action = "Eat" });
        Assert.Equal(HttpStatusCode.OK, action.StatusCode);
        var actionShape = ApiContractTests.ShapeOf(JsonNode.Parse(await action.Content.ReadAsStringAsync()))!;
        ApiContractTests.Optional(actionShape, "action", "string"); // devolver a escolha ao motor responde action nulo
        ApiContractTests.AssertMatchesContract("shape.player-action.json", actionShape);

        var logout = await client.PostAsync("/players/contrato/logout", null);
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        var logoutShape = ApiContractTests.ShapeOf(JsonNode.Parse(await logout.Content.ReadAsStringAsync()))!;
        ApiContractTests.Optional(logoutShape, "disappearedAtMs", "number"); // #63: a pessoa possuída retoma a vida (não some); o personagem próprio sai do mundo
        ApiContractTests.AssertMatchesContract("shape.player-logout.json", logoutShape);
    }

    /// <summary>#63 (AD-366): o personagem próprio sai do mundo e, ao voltar, a resposta de encarnar traz o relatório da volta.</summary>
    [Fact]
    public async Task The_own_character_leaves_the_world_and_comes_back_with_the_return_report()
    {
        _factory.Services.GetRequiredService<SimulationHost>().Resume();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var city = world.ActiveCities().First();
        var client = _factory.CreateClient();
        var created = await client.PostAsJsonAsync("/players/viajante/character", new { cityId = city.Id.Value, name = "Rui Viajante", seed = 2, money = 10 });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        long npcId = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["npcId"]!.GetValue<long>();

        var logout = JsonNode.Parse(await (await client.PostAsync("/players/viajante/logout", null)).Content.ReadAsStringAsync())!;
        Assert.True(logout["away"]!.GetValue<bool>());
        Assert.True(world.FindNpc(new LivingWorld.Domain.Shared.NpcId(npcId))!.IsAway);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/players/{npcId}/incarnate", new { playerId = "outro" })).StatusCode);

        var back = await client.PostAsJsonAsync($"/players/{npcId}/incarnate", new { playerId = "viajante" });
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        var report = JsonNode.Parse(await back.Content.ReadAsStringAsync())!["returned"]!;
        Assert.Equal(npcId, report["npcId"]!.GetValue<long>());
        var shape = ApiContractTests.ShapeOf(report)!;
        var person = new JsonObject { ["id"] = "number", ["name"] = "string", ["tie"] = "string" };
        foreach (string list in new[] { "know", "mourned", "remarried", "stillUnaware" })
            if (shape[list] is JsonValue) shape[list] = new JsonArray(person.DeepClone()); // lista vazia: a forma do item é a declarada
        ApiContractTests.Optional(shape, "declaredDeadDaysAfter", "number");
        ApiContractTests.Optional(shape, "declaredDeadBy", "string");
        ApiContractTests.AssertMatchesContract("shape.player-return.json", shape);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/players/viajante/logout", null)).StatusCode);
    }
}
