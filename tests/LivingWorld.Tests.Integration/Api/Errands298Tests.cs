using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#298: as ordens "Ir ao mercado" (com a lista) e "Ir ao posto de saúde" pela API: a roda de dentro de casa (<c>GET /players/{id}/reach</c>) oferece <c>kind: errands</c> com os verbos
/// <c>market</c> e <c>doctor</c>; <c>POST /players/{id}/interact</c> com <c>quantity</c> (a lista) faz o corpo sair pelo mesmo caminho do NPC, e a recusa (o posto fechado na chegada) é 409.</summary>
public class Errands298Tests : IClassFixture<LivingWorldApiFactory>
{
    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));
    private readonly LivingWorldApiFactory _factory;
    public Errands298Tests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task From_inside_the_house_the_player_orders_the_market_with_a_list_and_the_health_post_answers_by_its_hours()
    {
        var client = _factory.CreateClient();
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/sandbox-casal", Web))!;
        var definition = JsonNode.Parse(detail.PeriodDefinition.GetRawText())!.AsObject();
        definition["Seed"] = 29801;
        definition["StartHour"] = 9;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(definition.ToJsonString(), "Compras", "sandbox-casal"), Web)).StatusCode);
        var host = _factory.Services.GetRequiredService<SimulationHost>();
        host.Resume();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var incarnated = await client.PostAsJsonAsync($"/players/{marina.Id.Value}/incarnate", new { playerId = "compras" });
        Assert.True(incarnated.StatusCode == HttpStatusCode.OK, await incarnated.Content.ReadAsStringAsync());

        var reach = JsonNode.Parse(await client.GetStringAsync("/players/compras/reach"))!;
        var errands = reach["offers"]!.AsArray().Single(o => o!["kind"]!.GetValue<string>() == "errands")!;
        var verbs = errands["verbs"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();
        Assert.Contains("market", verbs);
        Assert.Contains("doctor", verbs);
        long id = errands["id"]!.GetValue<long>();

        // o posto (dado: 7h às 19h, de segunda a sábado) responde pelo horário da chegada
        long ms = world.CurrentDate.TotalMilliseconds, day = 24 * 3_600_000L;
        var doctor = Illness.DoctorOf(world)!;
        long at = ms + doctor.TravelMin * 60_000L;
        bool open = (at / day) % 7 != 0 && at % day >= doctor.OpenHour * 3_600_000L && at % day + doctor.ConsultMin * 60_000L <= doctor.CloseHour * 3_600_000L;
        if (!open)
        {
            var closed = await client.PostAsJsonAsync("/players/compras/interact", new { kind = "errands", id, verb = "doctor" });
            Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
            Assert.Contains("fechado", await closed.Content.ReadAsStringAsync());
        }

        var went = await client.PostAsJsonAsync("/players/compras/interact", new { kind = "errands", id, verb = "market", quantity = 6 });
        Assert.Equal(HttpStatusCode.OK, went.StatusCode);
        Assert.True(Groceries.IsAway(world, marina));
        var trip = world.Food!.Of(marina.Household!.Value.Value)!.Trip!;
        Assert.Equal(6, trip.Units);
        Assert.Equal(marina.Id.Value, trip.Npc);

        var twice = await client.PostAsJsonAsync("/players/compras/interact", new { kind = "errands", id, verb = "market", quantity = 6 });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode); // fora de casa a ordem não está na roda
    }
}
