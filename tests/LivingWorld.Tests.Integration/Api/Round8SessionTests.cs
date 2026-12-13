using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Players;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#271 (rodada 8): a sessão que sobrevive. Fechar o cliente sem sair não deixa o corpo preso: sem canal e sem sinal pelo prazo do cenário o hospedeiro solta a
/// posse, e quem reconecta com a mesma identidade a recupera.</summary>
public class Round8SessionTests : IClassFixture<LivingWorldApiFactory>
{
    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));
    private readonly LivingWorldApiFactory _factory;
    public Round8SessionTests(LivingWorldApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, PlayerCommandGateway Gateway, ManualClock Clock, WorldState World, long Npc)> Sandbox(ulong seed, bool deadAfter = true, int? deadline = null)
    {
        var client = _factory.CreateClient();
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/sandbox-casal", Web))!;
        var definition = JsonNode.Parse(detail.PeriodDefinition.GetRawText())!.AsObject();
        definition["Seed"] = seed;
        if (!deadAfter) definition["Players"]!.AsObject().Remove("SessionDeadAfterSeconds");
        if (deadline is { } seconds) definition["Players"]!["SessionDeadAfterSeconds"] = seconds;
        var created = await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(definition.ToJsonString(), "Sessão", "sandbox-casal"), Web);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        _factory.Services.GetRequiredService<SimulationHost>().Resume();
        var gateway = _factory.Services.GetRequiredService<PlayerCommandGateway>();
        var clock = new ManualClock(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        gateway.Clock = clock;
        gateway.Presence = new PlayerPresence(clock);
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        return (client, gateway, clock, world, world.Npcs.Single(n => n.Name == "Marina").Id.Value);
    }

    [Fact]
    public async Task A_dead_session_loses_the_body_after_the_scenario_deadline_and_the_same_identity_gets_it_back()
    {
        var (client, gateway, clock, world, marina) = await Sandbox(27101);
        var first = await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("alan", world.Npcs.Single(n => n.Id.Value == marina).ControllerId);

        clock.Now += TimeSpan.FromSeconds(30);
        Assert.Equal(0, gateway.ReleaseDeadSessions()); // ainda dentro do prazo (45 s)
        Assert.Equal("alan", world.Npcs.Single(n => n.Id.Value == marina).ControllerId);

        clock.Now += TimeSpan.FromSeconds(30);
        Assert.Equal(1, gateway.ReleaseDeadSessions());
        Assert.Null(world.Npcs.Single(n => n.Id.Value == marina).ControllerId);

        var again = await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode); // reconectar com a mesma identidade recupera o corpo
    }

    [Fact]
    public async Task A_live_session_keeps_the_body_with_an_open_channel_or_a_recent_request()
    {
        var (client, gateway, clock, world, marina) = await Sandbox(27102);
        await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });

        gateway.Presence.Connected("alan"); // canal aberto: vivo por mais que passe o tempo
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(0, gateway.ReleaseDeadSessions());
        gateway.Presence.Disconnected("alan"); // fechou: o prazo conta daqui
        clock.Now += TimeSpan.FromSeconds(30);
        gateway.Presence.Touch("alan"); // um pedido recente renova
        clock.Now += TimeSpan.FromSeconds(30);
        Assert.Equal(0, gateway.ReleaseDeadSessions());
        Assert.Equal("alan", world.Npcs.Single(n => n.Id.Value == marina).ControllerId);
    }

    [Fact]
    public async Task A_player_that_the_host_has_never_seen_counts_from_the_first_check_so_a_restart_does_not_trap_the_body_forever()
    {
        var (client, gateway, clock, world, marina) = await Sandbox(27103);
        await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });
        gateway.Presence = new PlayerPresence(clock); // processo novo: o mundo salvo traz o corpo preso, o hospedeiro não conhece ninguém

        Assert.Equal(0, gateway.ReleaseDeadSessions()); // primeira conferência: começa a contar
        clock.Now += TimeSpan.FromSeconds(50);
        Assert.Equal(1, gateway.ReleaseDeadSessions());
        Assert.Null(world.Npcs.Single(n => n.Id.Value == marina).ControllerId);
    }

    [Fact]
    public async Task Without_the_deadline_in_the_data_the_default_deadline_releases_a_player_who_stopped_answering()
    {
        // #225: antes, sem o campo no período, ninguém era solto e quem caía prendia o mundo no tempo real para sempre
        var (client, gateway, clock, world, marina) = await Sandbox(27104, deadAfter: false);
        await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });

        clock.Now += TimeSpan.FromSeconds(LivingWorld.Domain.Population.PlayerRules.DefaultSessionDeadAfterSeconds - 10);
        Assert.Equal(0, gateway.ReleaseDeadSessions()); // ainda dentro do prazo padrão
        Assert.Equal("alan", world.Npcs.Single(n => n.Id.Value == marina).ControllerId);

        clock.Now += TimeSpan.FromSeconds(20);
        Assert.Equal(1, gateway.ReleaseDeadSessions());
        Assert.Null(world.Npcs.Single(n => n.Id.Value == marina).ControllerId);
        Assert.DoesNotContain(world.Npcs, n => n.IsAlive && n.ControllerId is not null); // sem ninguém conduzindo, o mundo sai do tempo real
    }

    [Fact]
    public async Task A_zero_deadline_in_the_data_is_the_explicit_choice_of_never_releasing()
    {
        var (client, gateway, clock, world, marina) = await Sandbox(27106, deadline: 0);
        await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });

        clock.Now += TimeSpan.FromHours(3);
        Assert.Equal(0, gateway.ReleaseDeadSessions());
        Assert.Equal("alan", world.Npcs.Single(n => n.Id.Value == marina).ControllerId);
    }

    [Fact]
    public async Task The_release_goes_to_the_replayable_log()
    {
        var (client, gateway, clock, _, marina) = await Sandbox(27105);
        await client.PostAsJsonAsync($"/players/{marina}/incarnate", new { playerId = "alan" });
        var players = _factory.Services.GetRequiredService<LivingWorld.Simulation.Players.PlayerService>();
        clock.Now += TimeSpan.FromSeconds(60);
        gateway.ReleaseDeadSessions();
        Assert.Contains(players.Log.Records, r => r.Kind == LivingWorld.Simulation.Players.PlayerCommandKind.Release && r.PlayerId == "alan");
    }

    [Fact]
    public async Task In_local_mode_the_session_keeps_the_identity_the_client_saved_so_the_next_launch_reconnects_to_the_same_body_and_a_bad_id_or_public_mode_ignores_it()
    {
        var client = _factory.CreateClient();
        var first = await (await client.PostAsJsonAsync("/sessions", new { playerId = "p-guardado-1" })).Content.ReadFromJsonAsync<SessionResponse>();
        Assert.Equal("p-guardado-1", first!.PlayerId);
        Assert.NotEqual(first.SessionToken, (await (await client.PostAsJsonAsync("/sessions", new { playerId = "p-guardado-1" })).Content.ReadFromJsonAsync<SessionResponse>())!.SessionToken);
        var bad = await (await client.PostAsJsonAsync("/sessions", new { playerId = "tem espaço/e barra" })).Content.ReadFromJsonAsync<SessionResponse>();
        Assert.StartsWith("p-", bad!.PlayerId);
        Assert.NotEqual("tem espaço/e barra", bad.PlayerId);
        var none = await (await client.PostAsync("/sessions", null)).Content.ReadFromJsonAsync<SessionResponse>();
        Assert.StartsWith("p-", none!.PlayerId);

        using var required = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["PLAYER_AUTH"] = "required" })));
        var publicMode = await (await required.CreateClient().PostAsJsonAsync("/sessions", new { playerId = "p-guardado-1" })).Content.ReadFromJsonAsync<SessionResponse>();
        Assert.NotEqual("p-guardado-1", publicMode!.PlayerId); // em servidor público a identidade é sempre a do servidor
    }
}
