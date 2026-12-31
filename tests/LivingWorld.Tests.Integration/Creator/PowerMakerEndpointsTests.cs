using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Creator;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Integration.Creator;

/// <summary>#1440: as rotas do criador de poderes. Todo poder pronto que se pode copiar volta aceito, com a aparência dele.</summary>
public class PowerMakerEndpointsTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    [Fact]
    public async Task Every_ready_power_can_be_copied_and_the_engine_accepts_the_copy()
    {
        var client = factory.CreateClient();
        var answer = JsonNode.Parse(await client.GetStringAsync("/creator/power-maker"))!;
        Assert.NotEmpty(answer["maker"]!["cards"]!.AsArray());
        var ready = answer["ready"]!.AsArray();
        Assert.NotEmpty(ready);
        int drawn = 0;
        foreach (var power in ready)
        {
            var block = JsonNode.Parse((string)power!["block"]!)!;
            var verdict = await Weigh(client, block.ToJsonString());
            Assert.True(verdict["error"] is null, $"{power["id"]}: {verdict["error"]}");
            if ((string?)block["Cast"]?["EffectId"] is { Length: > 0 } effect)
            {
                Assert.Contains(block["Look"]!["effects"]!.AsArray(), e => (string?)e!["id"] == effect);
                drawn++;
            }
        }
        Assert.True(drawn > 0);
    }

    [Fact]
    public async Task What_does_not_serve_says_which_field()
    {
        var client = factory.CreateClient();
        var verdict = await Weigh(client, """{"Id":"a","Source":"b","Mode":"Active","Reliability":"Guaranteed","Effects":["combat.projectile:frio:20:30:5"],"Look":{"effects":[{"id":"a","kind":"x","colors":["ffffff"]}]}}""");
        Assert.Contains("Look.effects[0].kind", (string)verdict["error"]!);
        Assert.Equal("Look", (string)verdict["errorAt"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/creator/power-maker/weigh", new WeighPowerRequest("{"))).StatusCode);
    }

    private static async Task<JsonNode> Weigh(HttpClient client, string block)
    {
        var answer = await client.PostAsJsonAsync("/creator/power-maker/weigh", new WeighPowerRequest(block));
        string body = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.IsSuccessStatusCode, body);
        return JsonNode.Parse(body)!;
    }
}
