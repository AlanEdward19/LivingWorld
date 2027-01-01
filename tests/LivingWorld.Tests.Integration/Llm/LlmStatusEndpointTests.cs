using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Api.Conversation;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Llm;

/// <summary>#1458: a conta Claude do jogador pelo servidor inteiro, com a API de mentira contando cada pedido: só a fala do dono da conta, no
/// mesmo computador, chama o Claude; o mundo andando, a mente possuída pensando e quem entra de fora, nunca.</summary>
public class LlmStatusEndpointTests
{
    private const string Key = "sk-ant-falsa-NAO-VAZAR-1458";
    private const string From = "X-Test-From"; // de onde o pedido vem: o servidor de teste não tem conexão de verdade

    private sealed class FakeApi : HttpMessageHandler
    {
        public ConcurrentQueue<string> Calls { get; } = [];
        public int Talks => Calls.Count(c => c == "/v1/messages");
        public bool Down;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            string path = request.RequestUri!.AbsolutePath;
            Calls.Enqueue(path);
            if (Down) throw new HttpRequestException(HttpRequestError.ConnectionError);
            JsonNode body = path == "/v1/messages"
                ? new JsonObject
                {
                    ["id"] = "msg_1",
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["model"] = AnthropicOptions.DefaultModel,
                    ["stop_reason"] = "end_turn",
                    ["stop_sequence"] = null,
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = """{"dialogue":"Olá!","emotion":"friendly","intent":"answer","proposedActions":[]}""" }),
                    ["usage"] = new JsonObject { ["input_tokens"] = 1_000, ["output_tokens"] = 100, ["cache_read_input_tokens"] = 0, ["cache_creation_input_tokens"] = 0 },
                }
                : new JsonObject { ["id"] = AnthropicOptions.DefaultModel, ["type"] = "model", ["display_name"] = "Haiku", ["created_at"] = "2026-01-01T00:00:00Z" };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Origin : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, go) =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse(http.Request.Headers[From].FirstOrDefault() ?? "127.0.0.1");
                return go(http);
            });
            next(app);
        };
    }

    private static (WebApplicationFactory<Program> Server, FakeApi Api) Server()
    {
        var api = new FakeApi();
        var server = new LivingWorldApiFactory().WithWebHostBuilder(b => b.ConfigureTestServices(s => s
            .AddSingleton<IStartupFilter>(new Origin())
            .AddSingleton(new ClaudeAccount(new MemoryKeyVault(), null, new AnthropicOptions { BaseUrl = "http://fake.anthropic.local", Emotions = LlmProviderFactory.KnownEmotions }, api))));
        return (server, api);
    }

    private static HttpClient Owner(WebApplicationFactory<Program> server)
    {
        var client = server.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Token", LivingWorldApiFactory.AdminToken);
        return client;
    }

    private static async Task Link(HttpClient client) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/llm/account/link", new LlmLinkRequest(Key, true, DailyCapCents: 25))).StatusCode);

    /// <summary>Resposta das regras, sem aviso de falha e sem gasto.</summary>
    private static void ByRules(ConversationSendResponse body)
    {
        Assert.Equal("rules", body.Source);
        Assert.Equal("none", body.Fallback);
        Assert.Null(body.Usage);
    }

    private static async Task<ConversationSendResponse> Talk(HttpClient client, WebApplicationFactory<Program> server)
    {
        long id = server.Services.GetRequiredService<WorldHost>().Current.Npcs.First(n => n.IsAlive && n.CurrentAction != ActionType.Sleep).Id.Value;
        var start = (await (await client.PostAsJsonAsync("/conversations/start", new ConversationStartRequest(id))).Content.ReadFromJsonAsync<ConversationStartResponse>())!;
        var said = await client.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(start.SessionId!.Value, "Bom dia!"));
        await client.PostAsJsonAsync("/conversations/end", new ConversationEndRequest(start.SessionId.Value));
        return (await said.Content.ReadFromJsonAsync<ConversationSendResponse>())!;
    }

    [Fact]
    public async Task The_owner_links_talks_switches_off_and_forgets_without_a_restart_and_no_answer_has_the_key()
    {
        var (server, api) = Server();
        using var _ = server;
        var me = Owner(server);
        Assert.Equal(("not-linked", false), ((await me.GetFromJsonAsync<LlmStatusResponse>("/llm/status"))!.State, (await me.GetFromJsonAsync<LlmStatusResponse>("/llm/status"))!.Account!.KeySaved));
        var before = await Talk(me, server);
        ByRules(before); // sem conta

        var refused = await me.PostAsJsonAsync("/llm/account/link", new LlmLinkRequest(Key, Accepted: false));
        Assert.Equal((HttpStatusCode.BadRequest, "not-accepted"), (refused.StatusCode, (await refused.Content.ReadFromJsonAsync<LlmAccountError>())!.Error));
        Assert.Empty(api.Calls); // antes do aceite, nada sai

        string linked = await (await me.PostAsJsonAsync("/llm/account/link", new LlmLinkRequest(Key, true))).Content.ReadAsStringAsync();
        Assert.Contains("\"state\":\"linked\"", linked);
        var spoken = await Talk(me, server);
        Assert.Equal(("claude", "none", 1_100L), (spoken.Source, spoken.Fallback, spoken.Usage!.Tokens));
        string status = await me.GetStringAsync("/llm/status");
        Assert.Equal(150, JsonNode.Parse(status)!["account"]!["spentTodayMicros"]!.GetValue<long>());
        Assert.DoesNotContain("NAO-VAZAR", linked + status + new LlmLinkRequest(Key, true), StringComparison.Ordinal);

        await me.PostAsJsonAsync("/llm/account/settings", new LlmSettingsRequest(Enabled: false));
        ByRules(await Talk(me, server));
        await me.PostAsJsonAsync("/llm/account/settings", new LlmSettingsRequest(Enabled: true));
        Assert.Equal("claude", (await Talk(me, server)).Source);
        Assert.Equal(HttpStatusCode.OK, (await me.DeleteAsync("/llm/account")).StatusCode);
        ByRules(await Talk(me, server));
        Assert.Equal(2, api.Talks);
    }

    [Fact]
    public async Task Nobody_else_sees_changes_or_spends_the_account_of_the_owner()
    {
        var (server, api) = Server();
        using var _ = server;
        await Link(Owner(server));

        var visitor = Owner(server); // de outro computador, mesmo com o token de admin
        visitor.DefaultRequestHeaders.Add(From, "192.168.0.7");
        var sameMachine = server.CreateClient(); // outro jogador neste computador, sem o token
        var page = Owner(server);
        page.DefaultRequestHeaders.Add("Origin", "https://exemplo.test");
        var proxied = Owner(server);
        proxied.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        var rebound = Owner(server);
        rebound.DefaultRequestHeaders.Host = "exemplo.test";
        foreach (var other in (HttpClient[])[visitor, sameMachine, page, proxied, rebound])
        {
            var seen = (await other.GetFromJsonAsync<LlmStatusResponse>("/llm/status"))!;
            Assert.Equal(("remote", "none", null, 0), (seen.State, seen.Credential, seen.Account, seen.Usage.Calls));
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("/llm/account/link", new LlmLinkRequest(Key, true))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("/llm/account/settings", new LlmSettingsRequest(false))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync("/llm/account/test", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync("/llm/account")).StatusCode);
            var said = await Talk(other, server);
            ByRules(said);
        }
        Assert.Equal(0, api.Talks);
        Assert.Equal("claude", (await Talk(Owner(server), server)).Source);
    }

    /// <summary>A prova pedida: com a conta ligada, o mundo anda, gente conversa entre si, ofícios e coisas ganham nome e a mente possuída pensa, e
    /// nenhum pedido sai; a fala do jogador para um morador ou para a mente que ele possui faz um só.</summary>
    [Fact]
    public async Task With_the_account_on_only_what_the_player_says_calls_the_model()
    {
        var (server, api) = Server();
        using var _ = server;
        var me = Owner(server);
        await Link(me);
        var host = server.Services.GetRequiredService<WorldHost>();
        server.Services.GetRequiredService<SimulationHost>().Pause();
        server.Services.GetRequiredService<SimulationHost>().FastForward(24 * 10);
        server.Services.GetRequiredService<SimulationHost>().Resume();
        await me.GetStringAsync("/npcs?take=20");
        await me.GetStringAsync("/names");

        var session = (await (await me.PostAsync("/sessions", null)).Content.ReadFromJsonAsync<SessionResponse>())!;
        me.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.SessionToken);
        long npc = host.Current.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.DisappearedAtTick is null).Id.Value;
        Assert.Equal(HttpStatusCode.OK, (await me.PostAsync($"/players/{npc}/possess", null)).StatusCode);
        var ws = server.Server.CreateWebSocketClient();
        ws.ConfigureRequest = r => { r.Headers.Authorization = "Bearer " + session.SessionToken; r.Headers["X-Admin-Token"] = LivingWorldApiFactory.AdminToken; };
        using var socket = await ws.ConnectAsync(new Uri(server.Server.BaseAddress, "players/ws"), CancellationToken.None);
        Assert.NotNull(await Say(socket, """{"seq":1,"command":"mind"}""", push: false));
        var thought = await Say(socket, """{"seq":2,"command":"action","action":"Eat"}""", push: true); // com o painel da mente aberto
        Assert.Equal(("thought", "engine"), (thought["kind"]!.GetValue<string>(), thought["source"]!.GetValue<string>()));
        Assert.Equal(0, api.Talks);

        var reply = await Say(socket, """{"seq":3,"command":"mindSay","text":"Como você está?"}""", push: true);
        Assert.Equal("reply", reply["kind"]!.GetValue<string>());
        Assert.Equal(1, api.Talks);
        await me.PostAsync($"/players/{session.PlayerId}/logout", null);
        Assert.Equal("claude", (await Talk(me, server)).Source);
        Assert.Equal(2, api.Talks);
    }

    [Fact]
    public async Task With_the_network_down_the_rules_answer_and_the_reply_says_why()
    {
        var (server, api) = Server();
        using var _ = server;
        var me = Owner(server);
        await Link(me);
        api.Down = true;
        var said = await Talk(me, server);
        Assert.Equal(("rules", "offline"), (said.Source, said.Fallback));
        Assert.False(string.IsNullOrWhiteSpace(said.Dialogue));
        Assert.InRange(said.Usage!.RetryInSeconds, 1, 10);
        await Talk(me, server);
        Assert.Equal(1, api.Talks); // durante a espera nada vai à rede
        var status = (await me.GetFromJsonAsync<LlmStatusResponse>("/llm/status"))!;
        Assert.Equal(("offline", 0L, 2), (status.LastFallback, status.Account!.SpentTodayMicros, status.Usage.Offline));
    }

    private static async Task<JsonObject> Say(WebSocket socket, string json, bool push)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var buffer = new byte[64 * 1024];
        while (true) // a ordem entre a resposta do comando e o que a mente diz não é prometida
        {
            var got = await socket.ReceiveAsync(buffer, limit.Token);
            var message = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, got.Count))!.AsObject();
            if (message["push"] is not null == push) return message;
        }
    }
}
