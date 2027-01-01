using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Multiverse;
using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Invention;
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
        // #1166: a passagem em etapas é de quem conduz alguém num mundo que as tem
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.GetAsync("/multiverse/crossing")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync("/multiverse/crossing?playerId=sem-corpo")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await anyone.DeleteAsync("/multiverse/crossing?playerId=sem-corpo")).StatusCode);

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
        // #1463: dois universos sem raiz comum não têm "até quando foi uma só": o cliente recusava a resposta inteira
        Contract("multiverse-diff", await Json(diff), ("sharedUntilMs", "number"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/multiverse/diff?b={Guid.NewGuid()}")).StatusCode);

        // #1463: por um dia e por uma linha. Para uma linha não há instante, e o cliente recusava toda prévia de volta para casa (atMs nulo onde a forma pedia número)
        Assert.Null((await Json(await admin.GetAsync($"/multiverse/preview?universeId={universes[1]!["id"]}")))["atMs"]);
        foreach (string where in new[] { "toMs=0", $"universeId={universes[1]!["id"]}" })
            Contract("multiverse-preview", await Json(await admin.GetAsync("/multiverse/preview?" + where)), ("atMs", "number"), ("homeId", "string"), ("full", "string"), ("diedIn", "string"), ("unbuilt", new JsonArray("number")));
        // a prévia de um jogador diz quem ele conhece: só a sessão dele a lê (#1167: a linha do tempo filtrada por ele, também)
        var me = _factory.CreateClient();
        var session = await Json(await me.PostAsync("/sessions", null));
        string mine = session["playerId"]!.GetValue<string>();
        me.DefaultRequestHeaders.Authorization = new("Bearer", session["sessionToken"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync($"/multiverse/preview?toMs=0&playerId={mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await me.GetAsync("/multiverse/preview?toMs=0&playerId=outro")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync($"/multiverse/diff?b={universes[1]!["id"]}&playerId={mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await me.GetAsync($"/multiverse/diff?b={universes[1]!["id"]}&playerId=outro")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.GetAsync($"/multiverse/timeline?playerId={mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await me.GetAsync("/multiverse/timeline?playerId=outro")).StatusCode);
        me.DefaultRequestHeaders.Authorization = new("Bearer", "nao-existe");
        Assert.Equal(HttpStatusCode.Unauthorized, (await me.GetAsync($"/multiverse/preview?toMs=0&playerId={mine}")).StatusCode);
        // o jogador com o token do dono pode pedir como jogador: aí vale a regra dele
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, playerId = "sem-corpo", asPlayer = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, playerId = "sem-corpo", npcId = 1, asPlayer = true })).StatusCode);

        var enter = await admin.PostAsJsonAsync("/multiverse/enter", new { universeId = jumped["universe"]!["id"]!.GetValue<Guid>() });
        Assert.Equal(HttpStatusCode.OK, enter.StatusCode);
        var job = await Json(enter);
        Assert.True(job["entered"]!.GetValue<bool>());
        Contract("multiverse-job", job);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/multiverse/jobs/{job["jobId"]}")).StatusCode);
        Assert.Equal(1, World.BranchId.Value);

        // apagar, coletar e cancelar são ordens de admin (cancelar, também de quem pediu)
        string root = universes[0]!["id"]!.GetValue<string>(), line = universes[1]!["id"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.DeleteAsync($"/multiverse/universes/{line}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsync("/multiverse/collect", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.DeleteAsync($"/multiverse/jobs/{job["jobId"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.DeleteAsync($"/multiverse/jobs/{job["jobId"]}?playerId=outro")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/multiverse/jobs/{job["jobId"]}")).StatusCode); // já terminou
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/multiverse/jobs/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/multiverse/universes/{root}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/multiverse/universes/{line}")).StatusCode); // é o aberto
        Contract("multiverse-collect", await Json(await admin.PostAsync("/multiverse/collect", null)));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/multiverse/enter", new { universeId = root })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/multiverse/universes/{line}")).StatusCode);
    }

    /// <summary>#1064: quem só vive numa das linhas. O servidor diz o nome a quem administra; a quem joga, só o de quem ele conhece; a quem não diz quem é, quantos são.</summary>
    [Fact]
    public async Task Strangers_are_named_to_the_admin_and_only_counted_to_players_and_anonymous()
    {
        using var own = new LivingWorldApiFactory(); // mundo próprio: a linha e as mortes não pesam nos outros testes
        var admin = own.CreateAdminClient();
        var world = own.Services.GetRequiredService<WorldHost>().Current;
        if (world.Multiverse is null) world.UseMultiverse(new MultiverseRules());
        var library = own.Services.GetRequiredService<SavedWorldLibrary>();
        var gateway = own.Services.GetRequiredService<LivingWorld.Api.Players.PlayerCommandGateway>();
        var jumped = await Json(await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, enter = false }));
        string line = jumped["universe"]!["id"]!.GetValue<string>();

        var player = own.CreateClient();
        var session = await Json(await player.PostAsync("/sessions", null));
        string mine = session["playerId"]!.GetValue<string>();
        player.DefaultRequestHeaders.Authorization = new("Bearer", session["sessionToken"]!.GetValue<string>());
        string friend, stranger;
        lock (library.Gate)
        {
            var alive = world.Npcs.Where(n => n.IsAlive).ToList();
            var me = alive.First(n => alive.Count(o => o != n && !Knows(n, o)) > 1 && n.AgeYears(world.CurrentDate) > 20);
            var (one, other) = (alive.First(o => o != me && !Knows(me, o)), alive.Last(o => o != me && !Knows(me, o)));
            world.GetOrCreateRelationship(new(me.Id, one.Id), world.CurrentDate.TotalHours);
            me.MarkPlayerCharacter(mine);
            Assert.True(gateway.Embody(mine, me.Id, LivingWorld.Domain.Population.PossessionMode.Common));
            foreach (var gone in new[] { one, other }) gone.Die(world.CurrentDate);
            (friend, stranger) = (one.Name, other.Name);
        }
        try
        {
            foreach (string path in new[] { $"/multiverse/diff?b={line}", "/multiverse/preview?toMs=0" })
            {
                async Task<(List<string> People, int Count, bool Fact)> Ask(HttpClient who, string more = "")
                {
                    var answer = await who.GetAsync(path + more);
                    Assert.True(answer.IsSuccessStatusCode, $"{path}{more}: {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
                    var node = await Json(answer);
                    var side = node["inB"] ?? node;
                    var people = (side["onlyHere"] ?? side["gone"])!.AsArray().Select(p => p!["name"]!.GetValue<string>()).ToList();
                    return (people, (side["onlyHereCount"] ?? side["goneCount"])!.GetValue<int>(), node["inA"]?["firstDivergence"] is not null);
                }
                var whole = await Ask(admin);
                Assert.Contains(friend, whole.People);
                Assert.Contains(stranger, whole.People);
                var known = await Ask(player, $"&playerId={mine}");
                Assert.Equal([friend], known.People);
                var asPlayer = await Ask(admin, "&playerId=ninguem"); // o dono jogando pergunta como o personagem
                var anonymous = await Ask(own.CreateClient());
                foreach (var (people, _, fact) in new[] { asPlayer, anonymous })
                {
                    Assert.Empty(people);
                    Assert.False(fact);
                }
                Assert.True(whole.Count >= 2);
                Assert.Equal((whole.Count, whole.Count), (known.Count, anonymous.Count)); // o número é de todos
            }
        }
        finally { gateway.ReleaseBodiesOnOpen(); }

        bool Knows(LivingWorld.Domain.Population.Npc from, LivingWorld.Domain.Population.Npc to) => world.Relationships.ContainsKey(new(from.Id, to.Id));
    }

    /// <summary>#691: as rotas da incursão: quem pode, o que respondem e a forma que a tela do multiverso (#695) lê.</summary>
    [Fact]
    public async Task Incursions_start_mend_and_list_in_the_agreed_shape()
    {
        var admin = _factory.CreateAdminClient();
        var anyone = _factory.CreateClient();
        World.UseMultiverse(new MultiverseRules { Incursions = IncursionRules.Default with { Relief = new() { Remedies = [new IncursionRemedy(Remedy, 0.1)] } } });
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0, enter = false })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsJsonAsync("/multiverse/incursions", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await anyone.PostAsJsonAsync("/multiverse/incursions", new { playerId = "sem-corpo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/multiverse/incursions", new { causeId = "nada" })).StatusCode);
        // #1078: quem joga sozinho tem também o token de admin; o pedido como jogador vale pelo corpo que ele conduz, não pela ordem
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/multiverse/incursions", new { playerId = "sem-corpo", asPlayer = true })).StatusCode);
        Assert.Empty((await Json(await anyone.GetAsync("/multiverse/incursions"))).AsArray());
        var started = await admin.PostAsJsonAsync("/multiverse/incursions", new { });
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var view = await Json(started);
        Contract("multiverse-incursion", view);
        string id = view["id"]!.GetValue<string>();
        var listed = (await Json(await anyone.GetAsync("/multiverse/incursions"))).AsArray();
        Assert.Equal(id, listed[0]!["id"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsJsonAsync($"/multiverse/incursions/{id}/mend", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anyone.PostAsJsonAsync($"/multiverse/incursions/{id}/end", new { outcomeId = "evitada" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/multiverse/incursions/{id}/end", new { outcomeId = "nada" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/multiverse/incursions/{id}/mend", new { playerId = "sem-corpo", asPlayer = true })).StatusCode);
        await Player_mends_with_what_the_body_holds_and_pays_for_it(admin, id);
        var mended = await Json(await admin.PostAsJsonAsync($"/multiverse/incursions/{id}/mend", new { }));
        Assert.Equal(("ended", "averted"), (mended["stage"]!.GetValue<string>(), mended["outcomeKind"]!.GetValue<string>()));
        Contract("multiverse-incursion-ended", mended);
    }

    /// <summary>#1078: com o token de admin e <c>asPlayer</c>, quem remenda é o corpo conduzido: sem nada na mão, recusa e a fenda fica igual; com o remédio, gasta uma unidade dele. A mesma
    /// ordem sem <c>asPlayer</c> não toca no corpo.</summary>
    private async Task Player_mends_with_what_the_body_holds_and_pays_for_it(HttpClient admin, string id)
    {
        const string player = "remendao";
        var gateway = _factory.Services.GetRequiredService<LivingWorld.Api.Players.PlayerCommandGateway>();
        var npc = World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(World.CurrentDate) is > 20 and < 50);
        npc.MarkPlayerCharacter(player);
        Assert.True(gateway.Embody(player, npc.Id, LivingWorld.Domain.Population.PossessionMode.Common));
        try
        {
            async Task<double> Mended(bool asPlayer, double? amount, HttpStatusCode expected)
            {
                var answer = await admin.PostAsJsonAsync($"/multiverse/incursions/{id}/mend", new { playerId = player, asPlayer, amount });
                Assert.True(expected == answer.StatusCode, $"{answer.StatusCode}: {await answer.Content.ReadAsStringAsync()}");
                return (await Json(await admin.GetAsync("/multiverse/incursions"))).AsArray().Single(i => i!["id"]!.GetValue<string>() == id)!["relief"]!.GetValue<double>();
            }

            Hands.Take(World, npc);
            Assert.Equal(0, await Mended(asPlayer: true, null, HttpStatusCode.Forbidden));
            Assert.True(Hands.PickUp(World, npc, new ResourceType(Remedy), 2, 2).IsSuccess);
            long spent = World.ResourceConsumed.GetValueOrDefault(new ResourceType(Remedy));
            Assert.Equal(0.1, await Mended(asPlayer: true, 5, HttpStatusCode.OK), 4); // o que ele pede não conta: vale o que o remédio pode
            Assert.Equal((1L, spent + 1), (Hands.Of(World, npc).Quantity, World.ResourceConsumed.GetValueOrDefault(new ResourceType(Remedy))));
            Assert.Equal(0.15, await Mended(asPlayer: false, 0.05, HttpStatusCode.OK), 4);
            Assert.Equal(1L, Hands.Of(World, npc).Quantity);
        }
        finally { gateway.ReleaseBodiesOnOpen(); }
    }

    private const int Remedy = 1;

    /// <summary>Quem respondia era a pessoa daqui, com o que já se disse aqui: do outro lado da passagem a conversa acabou.</summary>
    [Fact]
    public async Task Conversation_does_not_follow_the_player_into_another_time()
    {
        var admin = _factory.CreateAdminClient();
        if (World.Multiverse is null) World.UseMultiverse(new MultiverseRules());
        var root = _factory.Services.GetRequiredService<SavedWorldLibrary>().CurrentId;
        JsonNode? session = null;
        foreach (long id in World.Npcs.Where(n => n.IsAlive).Select(n => n.Id.Value).ToArray())
            if ((session = (await Json(await admin.PostAsJsonAsync("/conversations/start", new { npcId = id })))["sessionId"]) is not null) break;
        Assert.NotNull(session);
        long talk = session.GetValue<long>();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/conversations/send", new { sessionId = talk, message = "Olá" })).StatusCode);

        var line = (await Json(await admin.PostAsJsonAsync("/multiverse/jump", new { toMs = 0 })))["universe"]!["id"]!.GetValue<Guid>();
        try
        {
            var after = await admin.PostAsJsonAsync("/conversations/send", new { sessionId = talk, message = "Lembra do que eu disse?" });
            Assert.Equal(HttpStatusCode.Conflict, after.StatusCode);
            Assert.Contains("session-ended", await after.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/multiverse/enter", new { universeId = root })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/multiverse/universes/{line}")).StatusCode);
        }
    }

    /// <summary>Durante uma travessia o mundo aberto não é trocado nem anda: as rotas respondem 409 com o motivo, e nada muda.</summary>
    [Fact]
    public async Task Routes_that_switch_or_move_the_open_world_answer_409_while_a_crossing_runs()
    {
        var admin = _factory.CreateAdminClient();
        var library = _factory.Services.GetRequiredService<SavedWorldLibrary>();
        var (moving, waits, world, date) = (library.Moving, library.Waits, World, World.CurrentDate);
        library.Moving = () => MultiverseService.BusyError;
        library.Waits = () => true;
        var simulation = _factory.Services.GetRequiredService<SimulationHost>();
        bool paused = simulation.IsPaused;
        simulation.Pause();
        try
        {
            string scenario = LivingWorld.Tests.Integration.World.WorldCreateEndpointsTests.FullValidScenario(690_409).ToJsonString();
            foreach (var response in new[]
            {
                await admin.PostAsync($"/worlds/{library.CurrentId}/load", null),
                await admin.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(scenario, "No meio")),
                await admin.PostAsync("/simulation/step", null),
            })
            {
                Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{response.RequestMessage!.RequestUri}: {response.StatusCode}");
                var body = await Json(response); // criar mundo sempre respondeu a frase solta
                Assert.Equal(MultiverseService.BusyError, (body is JsonObject ? body["error"]! : body).GetValue<string>());
            }
            Assert.Same(world, World);
            Assert.Equal(date, World.CurrentDate);
        }
        finally
        {
            (library.Moving, library.Waits) = (moving, waits);
            if (!paused) simulation.Resume();
        }
    }

    /// <param name="optional">O que o servidor pode mandar nulo ou omitir, com o tipo de quando vem.</param>
    private static void Contract(string name, JsonNode body, params (string Key, JsonNode Type)[] optional)
    {
        var shape = ApiContractTests.ShapeOf(body);
        foreach (var (key, type) in optional) ApiContractTests.Optional(shape, key, type);
        ApiContractTests.AssertMatchesContract($"shape.{name}.json", shape);
    }
}
