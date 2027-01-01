using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Llm;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#207: a mente da pessoa possuída só fala pelo canal persistente de quem a possui, e nada disso muda o mundo.</summary>
public class CaptiveMindChannelTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public CaptiveMindChannelTests(LivingWorldApiFactory factory) => _factory = factory;

    private WorldState World() => _factory.Services.GetRequiredService<WorldHost>().Current;
    private PlayerCommandGateway Gateway() => _factory.Services.GetRequiredService<PlayerCommandGateway>();

    private async Task<(HttpClient Client, SessionResponse Session, WebSocket Socket)> Enter()
    {
        var client = _factory.CreateClient();
        var session = (await (await client.PostAsync("/sessions", null)).Content.ReadFromJsonAsync<SessionResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.SessionToken);
        client.DefaultRequestHeaders.Add("X-Admin-Token", LivingWorldApiFactory.AdminToken);
        var ws = _factory.Server.CreateWebSocketClient();
        ws.ConfigureRequest = r => r.Headers.Authorization = "Bearer " + session.SessionToken;
        return (client, session, await ws.ConnectAsync(new Uri(_factory.Server.BaseAddress, "players/ws"), CancellationToken.None));
    }

    private async Task<long> Possess(HttpClient client)
    {
        long npc = World().Npcs.First(n => n.IsAlive && n.ControllerId is null && n.DisappearedAtTick is null).Id.Value;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/players/{npc}/possess", null)).StatusCode);
        return npc;
    }

    private static Task Post(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonObject> Read(WebSocket socket)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var buffer = new byte[64 * 1024];
        var got = await socket.ReceiveAsync(buffer, limit.Token);
        return JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, got.Count))!.AsObject();
    }

    /// <summary>Lê até ter a resposta do comando e o que foi empurrado: a ordem entre os dois não é prometida.</summary>
    private static async Task<(JsonObject Reply, JsonObject Push)> Both(WebSocket socket, string json)
    {
        await Post(socket, json);
        var first = await Read(socket);
        var second = await Read(socket);
        return first["push"] is null ? (first, second) : (second, first);
    }

    [Fact]
    public async Task Whoever_possesses_talks_and_hears_the_thoughts_and_any_other_session_is_refused()
    {
        _factory.Services.GetRequiredService<SimulationHost>().Resume();
        var (client, session, mine) = await Enter();
        var (_, _, theirs) = await Enter();
        long npc = await Possess(client);

        await Post(mine, """{"seq":1,"command":"mind"}""");
        var entered = await Read(mine);
        Assert.Equal(200, entered["status"]!.GetValue<int>());
        Assert.Equal(npc, entered["body"]!["npcId"]!.GetValue<long>());
        var facts = entered["body"]!["facts"]!.AsArray().Select(f => f!.GetValue<string>()).ToList();
        Assert.NotEmpty(facts);

        var (said, reply) = await Both(mine, """{"seq":2,"command":"mindSay","text":"Fale comigo"}""");
        Assert.Equal(200, said["status"]!.GetValue<int>());
        Assert.Equal(("mind", "reply", npc), (reply["push"]!.GetValue<string>(), reply["kind"]!.GetValue<string>(), reply["npcId"]!.GetValue<long>()));
        Assert.Contains(reply["text"]!.GetValue<string>(), facts); // sem LLM: a frase é um fato do estado

        var (acted, thought) = await Both(mine, """{"seq":3,"command":"action","action":"Eat"}""");
        Assert.Equal(200, acted["status"]!.GetValue<int>());
        Assert.Equal("thought", thought["kind"]!.GetValue<string>());
        Assert.NotEqual("", thought["text"]!.GetValue<string>());

        foreach (string command in (string[])[$$"""{"seq":1,"command":"mind","npcId":{{npc}}}""", $$"""{"seq":1,"command":"mindSay","npcId":{{npc}},"text":"oi"}"""])
        {
            await Post(theirs, command);
            var foreign = await Read(theirs); // e a primeira coisa que chega à outra sessão é a recusa: nada foi empurrado para ela
            Assert.Equal(403, foreign["status"]!.GetValue<int>());
            Assert.Null(foreign["body"]);
        }
        await Post(theirs, """{"seq":2,"command":"mind"}""");
        Assert.Equal(404, (await Read(theirs))["status"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/players/{session.PlayerId}/logout", null)).StatusCode);
        await Post(mine, """{"seq":4,"command":"mind"}""");
        Assert.Equal(404, (await Read(mine))["status"]!.GetValue<int>()); // solta a pessoa, acaba a conversa
    }

    /// <summary>#209 + #207: enquanto o possuidor não sabe o nome, nem o corpo do <c>mind</c>, nem o assunto do pensamento, nem o
    /// <c>/captive</c> o dizem; e a ordem dada por aqui deixa o mundo igual ao do motor sozinho com o mesmo registro.</summary>
    [Fact]
    public void Orders_and_the_captive_keep_the_unknown_name_and_the_mind_adds_nothing_to_the_world_of_the_order()
    {
        var simulation = _factory.Services.GetRequiredService<SimulationHost>();
        var gateway = Gateway();
        var log = _factory.Services.GetRequiredService<LivingWorld.Simulation.Players.PlayerService>().Log;
        simulation.Pause(); // o relógio parado: só as ordens mudam o mundo
        gateway.EnforcePause = false;
        var rules = World().Players;
        int delta = log.TickDeltaMs;
        string me = "mente-" + nameof(CaptiveMindChannelTests);
        var heard = new List<MindMessage>();
        using var listening = gateway.Mind.Listen(me, heard.Add);
        try
        {
            var world = World();
            world.UsePlayers(rules with { Possession = rules.Possession with { Knowledge = new LivingWorld.Domain.Population.PossessionKnowledge { Access = new LivingWorld.Domain.Population.MindAccessRules { Modes = new Dictionary<string, LivingWorld.Domain.Population.MindModeLimits> { ["full"] = new(0, 0) } } } } });
            long tick = world.CurrentDate.TotalHours;
            var body = world.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.DisappearedAtTick is null && n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true, DisappearedAtTick: null });
            var loved = world.FindNpc(body.Spouse!.Value)!;
            foreach (var one in (LivingWorld.Domain.Population.Npc[])[body, loved]) if (one.Interior is not null) one.ExitBuilding();
            loved.MoveTo(body.CurrentLocation, tick);
            string snapshot = WorldSnapshot.Serialize(world);
            int from = log.Count;
            Assert.True(gateway.SetTickDelta("admin", 100).Ok); // "ir até" só existe no passo fino

            PlayerReply Do(PlayerCommandRequest command) => gateway.Execute(me, command);
            Assert.True(Do(new(PlayerCommandKind.Incarnate, body.Id.Value, Mode: LivingWorld.Domain.Population.PossessionMode.Full)).Ok);
            Assert.True(PossessorLore.NameUnknown(world, body, loved));
            var hit = Do(new(PlayerCommandKind.Strike, loved.Id.Value));
            Assert.True(hit.Ok, hit.Error);
            Assert.True(Do(new(PlayerCommandKind.Act, Action: LivingWorld.Domain.Behavior.ActionType.Eat)).Ok);
            var go = Do(new(PlayerCommandKind.Go, loved.Id.Value));
            Assert.True(go.Ok, go.Error);

            Assert.Equal(["Golpeou", "Comeu", "Foi até"], heard.Select(m => string.Join(' ', m.About!.Split(' ').TakeWhile(w => w is "Golpeou" or "Comeu" or "Foi" or "até"))));
            string unknown = PossessorLore.NameFor(world, body, loved);
            Assert.Contains(unknown, heard[0].About);
            Assert.Contains(unknown, heard[2].About);
            string inside = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(gateway.EnterMind(me, null).Body))!.ToJsonString();
            var captive = gateway.Captive(me)!;
            Assert.Equal((loved.Id.Value, unknown), (captive.LastObjectionTarget, captive.LastObjectionTargetName)); // a objeção é mesmo contra quem ela ama
            Assert.DoesNotContain(System.Text.Json.JsonSerializer.Serialize(loved.Name).Trim('"'), inside + System.Text.Json.JsonSerializer.Serialize(heard));

            var records = log.Since(from).ToList();
            Assert.Equal(5, records.Count);
            var alone = PlayerReplay.Run(snapshot, records, new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()),
                new BufferingWorldEventSink(), world.CurrentDate.TotalMilliseconds);
            Assert.Equal(WorldSnapshot.CanonicalHash(alone), WorldSnapshot.CanonicalHash(world));
        }
        finally
        {
            gateway.Execute(me, new(PlayerCommandKind.Logout));
            gateway.SetTickDelta("admin", delta);
            World().UsePlayers(rules);
            gateway.EnforcePause = true;
            simulation.Resume();
        }
    }

    [Fact]
    public async Task A_wrong_name_written_in_the_conversation_is_a_gap_of_whoever_possesses_and_only_of_them()
    {
        var simulation = _factory.Services.GetRequiredService<SimulationHost>();
        var gateway = Gateway();
        var log = _factory.Services.GetRequiredService<PlayerService>().Log;
        var client = _factory.CreateClient();
        simulation.Pause();
        gateway.EnforcePause = false;
        var rules = World().Players;
        const string me = "conversa-707";
        try
        {
            var world = World();
            world.UsePlayers(rules with { Possession = rules.Possession with { Knowledge = new LivingWorld.Domain.Population.PossessionKnowledge { Access = new LivingWorld.Domain.Population.MindAccessRules { Modes = new Dictionary<string, LivingWorld.Domain.Population.MindModeLimits> { ["full"] = new(0, 0) } } } } });
            var body = world.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.DisappearedAtTick is null && n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true, DisappearedAtTick: null });
            var loved = world.FindNpc(body.Spouse!.Value)!;
            foreach (var one in (LivingWorld.Domain.Population.Npc[])[body, loved]) if (one.Interior is not null) one.ExitBuilding();
            loved.MoveTo(body.CurrentLocation, world.CurrentDate.TotalHours);
            loved.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalHours);
            Assert.True(gateway.Execute(me, new(PlayerCommandKind.Incarnate, body.Id.Value, Mode: LivingWorld.Domain.Population.PossessionMode.Full)).Ok);
            var wrong = world.Npcs.First(n => n.IsAlive && n.GivenName != loved.GivenName && n.GivenName != body.GivenName);
            var start = (await (await client.PostAsJsonAsync("/conversations/start", new { npcId = loved.Id.Value })).Content.ReadFromJsonAsync<JsonObject>())!;
            long talk = start["sessionId"]!.GetValue<long>();
            async Task<string?> Say(string text, string? who)
            {
                var sent = await client.PostAsJsonAsync("/conversations/send", new { sessionId = talk, message = text, playerId = who });
                Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
                return (await sent.Content.ReadFromJsonAsync<JsonObject>())!["note"]?.GetValue<string>();
            }

            int before = log.Count;
            Assert.Null(await Say($"Oi {wrong.GivenName}!", null)); // sem dizer quem fala, como antes
            Assert.Null(await Say($"Oi {wrong.GivenName}!", "outro"));
            Assert.Equal(before, log.Count);
            Assert.True(PossessorLore.NameUnknown(world, body, loved));

            Assert.Contains(loved.Name, await Say($"Oi {wrong.GivenName}!", me)); // a pessoa corrige
            var record = Assert.Single(log.Since(before));
            Assert.Equal((DialogueOffers.Kind, loved.Id.Value, true), (record.Interaction, record.TargetId, record.Verb!.StartsWith(PossessorLore.NameVerb)));
            Assert.Contains(world.Possession!.Suspicions, x => x.Observer == loved.Id.Value && x.Body == body.Id.Value && x.Value > 0);
            Assert.Null(await Say($"Oi {wrong.GivenName}!", me)); // já sabe o nome
        }
        finally
        {
            gateway.Execute(me, new(PlayerCommandKind.Logout));
            World().UsePlayers(rules);
            gateway.EnforcePause = true;
            simulation.Resume();
        }
    }

    [Fact]
    public async Task Nobody_speaks_in_a_conversation_as_another_session()
    {
        var (client, _, socket) = await Enter();
        long talk = (await (await client.PostAsJsonAsync("/conversations/start", new { npcId = World().Npcs.First(n => n.IsAlive && n.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep).Id.Value })).Content.ReadFromJsonAsync<JsonObject>())!["sessionId"]!.GetValue<long>();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/conversations/send", new { sessionId = talk, message = "oi", playerId = "outro" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/conversations/send", new { sessionId = talk, message = "oi" })).StatusCode);
        socket.Dispose();
    }

    [Fact]
    public async Task In_another_language_the_captive_mind_answers_with_the_engine_and_no_llm_is_called()
    {
        int asked = 0;
        var hub = new MindHub { ProviderName = "scripted", Provider = new Scripted(_ => { Interlocked.Increment(ref asked); return "Estou com medo."; }), Emotions = ["concerned"] };
        var mind = new MindSnapshot(1, "Ana", LivingWorld.Domain.Population.Sex.Female, LivingWorld.Domain.Population.PossessionMind.Default, [new("anger", "Estou com raiva."), new("fear", "Estou com medo.")], "afraid");
        var heard = new TaskCompletionSource<MindMessage>();
        using var listening = hub.Listen("alan", m => heard.TrySetResult(m));
        Assert.True(hub.Say("alan", mind, "Are you afraid?", () => true, rulesOnly: true));
        var reply = await heard.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(("engine", "Estou com medo."), (reply.Source, reply.Text)); // responde ao que foi perguntado
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task Whoever_hears_the_reply_can_speak_again_at_once()
    {
        var hub = new MindHub();
        var mind = new MindSnapshot(1, "Ana", LivingWorld.Domain.Population.Sex.Female, LivingWorld.Domain.Population.PossessionMind.Default, [new("fear", "Estou com medo.")], "afraid");
        var again = new TaskCompletionSource<bool>();
        using var listening = hub.Listen("alan", _ => again.TrySetResult(hub.Say("alan", mind, "E agora?", () => false)));
        Assert.True(hub.Say("alan", mind, "Oi", () => true));
        Assert.True(await again.Task.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    private sealed class Scripted(Func<LlmContext, string> says) : ILlmProvider
    {
        public Task<LlmResponse> GetResponseAsync(LlmContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmResponse(says(context), "concerned", "answer", [], []));
    }

    [Fact]
    public async Task The_llm_puts_the_state_in_words_an_invented_fact_falls_back_to_the_engine_and_the_world_hash_does_not_move()
    {
        _factory.Services.GetRequiredService<SimulationHost>().Pause(); // mundo parado: só a conversa poderia mudá-lo
        var hub = Gateway().Mind;
        var (provider, name) = (hub.Provider, hub.ProviderName);
        var (client, session, socket) = await Enter();
        _factory.Services.GetRequiredService<SimulationHost>().Resume();
        await Possess(client);
        _factory.Services.GetRequiredService<SimulationHost>().Pause();
        try
        {
            string before = WorldSnapshot.CanonicalHash(World());
            hub.ProviderName = "scripted";
            hub.Provider = new Scripted(c => $"Eu sinto. {c.BeliefFacts![0]}");
            var (_, honest) = await Both(socket, """{"seq":1,"command":"mindSay","text":"Como você está?"}""");
            hub.Provider = new Scripted(c => $"Eu sinto. {c.BeliefFacts![0]} O dragão voltou.");
            var (_, invented) = await Both(socket, """{"seq":2,"command":"mindSay","text":"Como você está?"}""");

            Assert.Equal(("scripted", "none"), (honest["source"]!.GetValue<string>(), honest["fallback"]!.GetValue<string>()));
            Assert.StartsWith("Eu sinto.", honest["text"]!.GetValue<string>());
            Assert.Equal("engine", invented["source"]!.GetValue<string>());
            Assert.NotEqual("none", invented["fallback"]!.GetValue<string>());
            Assert.DoesNotContain("dragão", invented["text"]!.GetValue<string>());
            Assert.Equal(before, WorldSnapshot.CanonicalHash(World()));
        }
        finally
        {
            (hub.Provider, hub.ProviderName) = (provider, name);
            _factory.Services.GetRequiredService<SimulationHost>().Resume();
            await client.PostAsync($"/players/{session.PlayerId}/logout", null);
        }
    }
}
