using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#600: pela API, o uso pedido logo depois de entrar no corpo (o guia aberto segura o relógio: nenhum tick correu) começa andando de onde o
/// corpo está; antes a resposta já dizia <c>do</c>, com o corpo longe do lugar do uso.</summary>
public class UseBeforeFirstTick600Tests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));

    [Fact]
    public async Task A_use_right_after_entering_the_body_answers_walk_with_the_body_where_it_was()
    {
        var client = factory.CreateClient();
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/sandbox-casal", Web))!;
        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(detail.PeriodDefinition.GetRawText(), "Uso", "sandbox-casal"), Web);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        factory.Services.GetRequiredService<SimulationHost>().Resume();
        long marina = factory.Services.GetRequiredService<WorldHost>().Current.Npcs.Single(n => n.Name == "Marina").Id.Value;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "ana" })).StatusCode);

        var before = await Pose(client);
        var reach = (await client.GetFromJsonAsync<JsonObject>("/players/ana/reach"))!;
        double Far(JsonNode offer) => Math.Max(Math.Abs((double)offer["x"]! + 0.5 - (double)before["fx"]!), Math.Abs((double)offer["y"]! + 0.5 - (double)before["fy"]!));
        var chair = reach["offers"]!.AsArray().Where(o => (string?)o!["label"] == "Cadeira").OrderByDescending(o => Far(o!)).First()!;
        Assert.True(Far(chair) >= 1, $"a cadeira está a {Far(chair)} células");

        var answer = await client.PostAsJsonAsync("/players/ana/interact", new { kind = "object", id = (long)chair["id"]!, verb = "use:meal" });
        var body = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == HttpStatusCode.OK, body);

        var after = await Pose(client);
        Assert.Equal("walk", (string?)after["busy"]!["phase"]);
        Assert.Equal((double)before["fx"]!, (double)after["fx"]!, 3);
        Assert.Equal((double)before["fy"]!, (double)after["fy"]!, 3);
    }

    /// <summary>A pose de agora: o passo nulo responde com ela e não move ninguém.</summary>
    private static async Task<JsonObject> Pose(HttpClient client)
    {
        var reply = await client.PostAsJsonAsync("/players/ana/walk", new { dx = 0, dy = 0 });
        var body = await reply.Content.ReadAsStringAsync();
        Assert.True(reply.StatusCode == HttpStatusCode.OK, body);
        var json = JsonNode.Parse(body)!.AsObject();
        return json["pose"]?.AsObject() ?? json;
    }
}
