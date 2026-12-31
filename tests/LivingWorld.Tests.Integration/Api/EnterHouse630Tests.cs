using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#630: "Porta: Entrar" com o corpo na soleira é um passo só (a porta); a pose da resposta diz o prédio e a posição fina
/// dentro da célula da porta, a mesma que o próximo passo do motor usa. Antes a posição fina ficava na soleira (fora) e o cliente
/// desenhava o corpo do lado de fora com o prédio já dito "dentro".</summary>
public class EnterHouse630Tests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public EnterHouse630Tests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Entering_from_the_doorstep_answers_a_pose_inside_the_door_cell_with_the_building()
    {
        var client = _factory.CreateClient();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var npc = world.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(world.CurrentDate) >= 18 && n.Household is not null);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc.Id.Value}/incarnate", new { playerId = "entra630" })).StatusCode);
        var (house, door, doorstep) = world.Buildings.Where(b => b.Position is not null && b.CompletedAtTick <= world.CurrentDate.TotalHours)
            .OrderBy(b => b.Id.Value).Select(b => (b, PlayerGround.DoorOf(b)!.Value))
            .Where(x => PlayerGround.At(world, x.Item2.Doorstep) is null && world.Map.TryGetCell(x.Item2.Doorstep, out _)
                && PlayerGround.PersonAt(world, npc, x.Item2.Doorstep) is null && PlayerGround.PersonAt(world, npc, x.Item2.Door) is null)
            .Select(x => (x.b, x.Item2.Door, x.Item2.Doorstep)).First();
        npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        npc.ExitBuilding();
        npc.MoveTo(doorstep, world.CurrentDate.TotalHours);
        // o corpo chegou andando: a posição fina é a da soleira, a um canto da célula
        npc.SetFine(new FinePose(doorstep.X * FinePose.PerCell + 300, doorstep.Y * FinePose.PerCell + 700, 0, 0, world.CurrentDate.TotalMilliseconds));

        var entered = await client.PostAsJsonAsync("/players/entra630/interact", new { kind = "door", id = house.Id.Value, verb = "enter" });
        Assert.Equal(HttpStatusCode.OK, entered.StatusCode);
        var pose = JsonNode.Parse(await entered.Content.ReadAsStringAsync())!["pose"]!;
        Assert.Equal(house.Id.Value, pose["buildingId"]!.GetValue<long>());
        Assert.Equal((door.X, door.Y), (pose["x"]!.GetValue<int>(), pose["y"]!.GetValue<int>()));
        Assert.Equal((door.X, door.Y), ((int)Math.Floor(pose["fx"]!.GetValue<double>()), (int)Math.Floor(pose["fy"]!.GetValue<double>())));

        // a pose que o cliente pergunta em seguida (rumo zero) é a mesma: nada salta
        var asked = JsonNode.Parse(await (await client.PostAsJsonAsync("/players/entra630/walk", new { dx = 0, dy = 0 })).Content.ReadAsStringAsync())!;
        Assert.Equal((pose["fx"]!.GetValue<double>(), pose["fy"]!.GetValue<double>()), (asked["fx"]!.GetValue<double>(), asked["fy"]!.GetValue<double>()));

        // #956: e a pose lida sem comando também é a mesma, sem gravar nada
        var log = _factory.Services.GetRequiredService<PlayerService>().Log;
        int recorded = log.Count;
        var read = JsonNode.Parse(await (await client.GetAsync("/players/entra630/pose")).Content.ReadAsStringAsync())!;
        Assert.Equal((asked["fx"]!.GetValue<double>(), asked["fy"]!.GetValue<double>(), house.Id.Value, recorded),
            (read["fx"]!.GetValue<double>(), read["fy"]!.GetValue<double>(), read["buildingId"]!.GetValue<long>(), log.Count));

        await client.PostAsync("/players/entra630/logout", null);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/players/entra630/pose")).StatusCode);
    }
}
