using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Integration.Visual;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#690: as rotas <c>/multiverse/*</c> por HTTP: quem pode, o que respondem e a forma que o cliente (#689) lê.</summary>
public class MultiverseRoutesTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public MultiverseRoutesTests(LivingWorldApiFactory factory)
    {
        _factory = factory;
        _factory.CreateClient();
    }

    private LivingWorld.Simulation.Core.WorldState World => _factory.Services.GetRequiredService<WorldHost>().Current;

    private static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    [Fact]
    public async Task Universes_timeline_jump_and_enter_answer_the_agreed_shape()
    {
        var admin = _factory.CreateAdminClient();
        if (World.Multiverse is null)
        {
            var off = await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0 });
            Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
            World.UseMultiverse(new MultiverseRules());
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.CreateClient().PostAsJsonAsync("/multiverse/jump", new { toMs = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.CreateClient().PostAsJsonAsync("/multiverse/enter", new { universeId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/multiverse/enter", new { universeId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/multiverse/timeline?limit=0")).StatusCode);

        // o jogador: sem conduzir ninguém, nada; mandar outra pessoa é do admin
        var anyone = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Conflict, (await anyone.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, playerId = "sem-corpo" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, playerId = "sem-corpo", npcId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, npcId = 999999 })).StatusCode);

        var jump = await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, enter = false });
        Assert.Equal(HttpStatusCode.OK, jump.StatusCode);
        var jumped = await Json(jump);
        Contract("multiverse-jump", jumped);
        var universes = (await Json(await admin.GetAsync("/multiverse/universes"))).AsArray();
        Assert.Equal(2, universes.Count);
        Contract("multiverse-universe", universes[1]!);
        Contract("multiverse-timeline", await Json(await admin.GetAsync("/multiverse/timeline")));

        var diff = await admin.GetAsync($"/multiverse/diff?b={universes[1]!["id"]}");
        Assert.Equal(HttpStatusCode.OK, diff.StatusCode);
        Contract("multiverse-diff", await Json(diff));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/multiverse/diff?b={Guid.NewGuid()}")).StatusCode);

        var enter = await admin.PostAsJsonAsync("/multiverse/enter", new { universeId = jumped["universe"]!["id"]!.GetValue<Guid>() });
        Assert.Equal(HttpStatusCode.OK, enter.StatusCode);
        var job = await Json(enter);
        Assert.True(job["entered"]!.GetValue<bool>());
        Contract("multiverse-job", job);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/multiverse/jobs/{job["jobId"]}")).StatusCode);
        Assert.Equal(1, World.BranchId.Value);
    }

    private static void Contract(string name, JsonNode body) => ApiContractTests.AssertMatchesContract($"shape.{name}.json", ApiContractTests.ShapeOf(body));
}
