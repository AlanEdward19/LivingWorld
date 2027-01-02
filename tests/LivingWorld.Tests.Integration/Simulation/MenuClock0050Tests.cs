using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Simulation;

/// <summary>ADR-0050 (adendo): no servidor ligado pelo jogo, enquanto ninguém entrou num mundo (o menu), tempo nenhum passa. Dentro do mundo, e num
/// servidor só de simulação, tudo anda como sempre.</summary>
public sealed class MenuClock0050Tests : IDisposable
{
    private static readonly JsonSerializerOptions Web = LivingWorld.Api.Realtime.WireMillis.Apply(new(JsonSerializerDefaults.Web));
    private readonly string _root = Directory.CreateTempSubdirectory("lw-menu-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task At_the_menu_no_time_passes_until_someone_enters_and_again_after_the_last_one_leaves()
    {
        using var factory = Server(menu: true);
        var client = factory.CreateClient();
        Assert.Equal(0, Run(factory, 20));
        Assert.True(await Awaits(client));

        await Look(client, "a", "World"); // a tela do mundo abriu, mas a entrada (a carga, o filme) não acabou
        Assert.Equal(0, Run(factory, 5));
        await client.PostAsync("/simulation/enter", null);
        Assert.Equal(5, Run(factory, 5)); // só olhando, o ritmo ocioso de sempre
        Assert.False(await Awaits(client));

        await Look(client, "b", "World"); // outro jogador na rede
        await Look(client, "a", null); // o primeiro volta ao menu
        Assert.Equal(5, Run(factory, 5));
        await Look(client, "b", null);
        Assert.Equal(0, Run(factory, 20));
        Assert.True(await Awaits(client));

        // passo e ano pedidos valem também no menu, e não soltam o relógio
        Assert.Equal(HttpStatusCode.OK, (await Admin(client, "/simulation/step")).StatusCode);
        Assert.Equal(0, Run(factory, 5));
        Assert.Equal(HttpStatusCode.OK, (await Admin(client, "/simulation/resume")).StatusCode); // mandar andar solta
        Assert.Equal(5, Run(factory, 5));
    }

    [Fact]
    public async Task A_body_waits_at_the_hour_it_was_left_and_entering_it_is_not_refused()
    {
        long marina, left;
        using (var factory = Server(menu: true))
        {
            var client = factory.CreateClient();
            await Create(client);
            Assert.Equal(0, Run(factory, 10)); // criado, ainda no assistente
            marina = World(factory).Npcs.Single(n => n.Name == "Marina").Id.Value;
            await Enter(client, marina);
            Assert.False(await Awaits(client));
            long before = World(factory).CurrentDate.TotalMilliseconds;
            factory.Services.GetRequiredService<TickLoopService>().RunOneCycle();
            Assert.True(World(factory).CurrentDate.TotalMilliseconds > before);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/players/alan/logout", null)).StatusCode);
            left = World(factory).CurrentDate.TotalMilliseconds;
            Run(factory, 20);
            Assert.Equal(left, World(factory).CurrentDate.TotalMilliseconds);
        }
        using (var factory = Server(menu: true)) // outro dia: liga o jogo e fica no menu
        {
            var client = factory.CreateClient();
            Run(factory, 60);
            Assert.Equal(left, World(factory).CurrentDate.TotalMilliseconds);
            await Enter(client, marina);
            Assert.Equal(left, World(factory).CurrentDate.TotalMilliseconds);

            var id = factory.Services.GetRequiredService<SavedWorldLibrary>().CurrentId; // e pela lista de mundos é igual
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/players/alan/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/worlds/{id}/load", null)).StatusCode);
            Assert.True(await Awaits(client));
            Assert.Equal(0, Run(factory, 20));
            await Enter(client, marina);
        }
    }

    [Fact]
    public async Task A_server_without_a_menu_runs_alone_as_before()
    {
        using var factory = Server(menu: false);
        var client = factory.CreateClient();
        Assert.False(await Awaits(client));
        Assert.Equal(20, Run(factory, 20));
        await Look(client, "a", "World");
        await Look(client, "a", null);
        Assert.Equal(20, Run(factory, 20));
    }

    /// <summary>Quantas horas de mundo passam em tantas voltas do laço.</summary>
    private static long Run(WebApplicationFactory<global::Program> factory, int cycles)
    {
        var loop = factory.Services.GetRequiredService<TickLoopService>();
        long from = World(factory).CurrentDate.TotalHours;
        for (int i = 0; i < cycles; i++) loop.RunOneCycle();
        return World(factory).CurrentDate.TotalHours - from;
    }

    private static LivingWorld.Simulation.Core.WorldState World(WebApplicationFactory<global::Program> factory) => factory.Services.GetRequiredService<WorldHost>().Current;

    private static async Task Look(HttpClient client, string source, string? kind) => Assert.Equal(HttpStatusCode.OK,
        (await client.PostAsJsonAsync("/observation/scope", new { sourceId = source, scope = kind is null ? null : new { kind } })).StatusCode);

    private static async Task Enter(HttpClient client, long npc) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/players/{npc}/incarnate", new { playerId = "alan" })).StatusCode);

    private static async Task<bool> Awaits(HttpClient client)
    {
        var status = JsonNode.Parse(await client.GetStringAsync("/simulation/status"))!;
        bool awaits = status["awaitsEntry"]?.GetValue<bool>() == true;
        if (awaits) Assert.True(status["isPaused"]!.GetValue<bool>()); // a tela mostra o relógio parado
        return awaits;
    }

    private static Task<HttpResponseMessage> Admin(HttpClient client, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-Admin-Token", "menu-teste");
        return client.SendAsync(request);
    }

    private static async Task Create(HttpClient client)
    {
        var detail = (await client.GetFromJsonAsync<PeriodDetailResponse>("/periods/sandbox-casal", Web))!;
        var definition = JsonNode.Parse(detail.PeriodDefinition.GetRawText())!.AsObject();
        definition["Seed"] = 5050UL;
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/worlds/create", new CreateWorldRequest(definition.ToJsonString(), "Menu", "sandbox-casal"), Web)).StatusCode);
    }

    private WebApplicationFactory<global::Program> Server(bool menu) => new WebApplicationFactory<global::Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("ConnectionStrings:World", $"Data Source={Path.Combine(_root, "legacy.db")};Pooling=False");
        b.UseSetting("WorldsDirectory", Path.Combine(_root, "worlds"));
        b.UseSetting("TICK_LOOP_ENABLED", "false"); // quem anda é o teste
        b.UseSetting("ADMIN_TOKEN", "menu-teste");
        b.UseSetting("LW_WAITS_AT_MENU", menu ? "true" : "false");
    });
}
