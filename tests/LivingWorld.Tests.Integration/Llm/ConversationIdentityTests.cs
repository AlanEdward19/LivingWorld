using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LivingWorld.Api.Conversation;
using LivingWorld.Api.Players;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Llm;

/// <summary>#1000: num servidor aberto a outras máquinas, a conversa pede a sessão do jogador, e a de um não é de outro.</summary>
public sealed class ConversationIdentityTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    private WebApplicationFactory<Program> Exposed() => factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
        c.AddInMemoryCollection(new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required" })));

    private static HttpClient As(WebApplicationFactory<Program> server, string token)
    {
        var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Without_a_session_every_conversation_route_is_401()
    {
        using var server = Exposed();
        foreach (var client in new[] { server.CreateClient(), As(server, "nao-existe") })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/conversations/start", new ConversationStartRequest(0))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(1, "oi"))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/conversations/end", new ConversationEndRequest(1))).StatusCode);
        }
    }

    [Fact]
    public async Task The_conversation_of_one_player_is_not_of_another()
    {
        using var server = Exposed();
        var tokens = server.Services.GetRequiredService<PlayerSessionTokens>();
        HttpClient ana = As(server, tokens.Create("ana").Token), bia = As(server, tokens.Create("bia").Token);
        var world = server.Services.GetRequiredService<WorldHost>().Current;
        ConversationStartResponse? open = null;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).Take(20)) // o primeiro que aceita conversar
        {
            open = await (await ana.PostAsJsonAsync("/conversations/start", new ConversationStartRequest(npc.Id.Value))).Content.ReadFromJsonAsync<ConversationStartResponse>();
            if (open!.SessionId is not null) break;
        }
        long session = open!.SessionId!.Value;

        Assert.Equal(HttpStatusCode.Forbidden, (await bia.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(session, "oi"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(session, "oi", "bia"))).StatusCode); // em nome de outra
        Assert.Equal(HttpStatusCode.Forbidden, (await bia.PostAsJsonAsync("/conversations/end", new ConversationEndRequest(session))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(session, "oi"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.PostAsJsonAsync("/conversations/end", new ConversationEndRequest(session))).StatusCode);
    }

    /// <summary>A resposta deixa lembrança e relação: vai ao registro, e o registro repetido dá o mesmo mundo sem perguntar de novo.</summary>
    [Fact]
    public async Task A_reply_goes_to_the_session_log()
    {
        var client = factory.CreateClient();
        var players = factory.Services.GetRequiredService<PlayerService>();
        var world = factory.Services.GetRequiredService<WorldHost>().Current;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).Take(20))
        {
            var open = await (await client.PostAsJsonAsync("/conversations/start", new ConversationStartRequest(npc.Id.Value))).Content.ReadFromJsonAsync<ConversationStartResponse>();
            if (open!.SessionId is not { } session) continue;
            var reply = await (await client.PostAsJsonAsync("/conversations/send", new ConversationSendRequest(session, "Bom dia!"))).Content.ReadFromJsonAsync<ConversationSendResponse>();
            Assert.Contains(players.Log.Records, r => r.Kind == PlayerCommandKind.Talk && r.TargetId == npc.Id.Value && r.Text == reply!.Dialogue);
            return;
        }

        Assert.Fail("ninguém aceitou conversar");
    }
}
