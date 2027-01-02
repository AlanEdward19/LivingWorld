using System.Net;
using System.Net.Http.Json;
using LivingWorld.Api.World;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Api;

/// <summary>#1266: toda ordem de autoria e da lista de acompanhados muda o mundo entre dois passos do relógio, com a trava que o laço segura enquanto anda.</summary>
public sealed class OrdersBetweenTicksTests : IClassFixture<LivingWorldApiFactory>, IDisposable
{
    private readonly WebApplicationFactory<Program> factory;

    public OrdersBetweenTicksTests(LivingWorldApiFactory shared)
    {
        factory = shared.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["ADMIN_TOKEN"] = "chave-do-teste" })));
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 32), io); // cada ordem à espera da trava prende um fio
    }

    public void Dispose() => factory.Dispose();

    /// <summary>Com a senha de admin: sem ela, criar família e oficina é recusado antes de chegar ao mundo.</summary>
    private HttpClient Admin()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Token", "chave-do-teste");
        return client;
    }

    private WorldHost Host => factory.Services.GetRequiredService<WorldHost>();
    private object Gate => factory.Services.GetRequiredService<SavedWorldLibrary>().Gate;

    /// <summary>As rotas que mudam o mundo, achadas nos endpoints do host (a nova entra sozinha), cada uma com um corpo que passa pela borda.</summary>
    private List<(string Method, string Route, object? Body)> Orders(long who, long other)
    {
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } raw && (raw.StartsWith("/authoring/", StringComparison.Ordinal) || raw.EndsWith("/watchlist", StringComparison.Ordinal)))
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Where(m => m != "GET").Select(m => (Method: m, Raw: e.RoutePattern.RawText!)));
        return [.. routes.Select(r => (r.Method, r.Raw.Replace("{id:long}", who.ToString()), Body(r.Raw)))];

        object? Body(string raw) => raw[(raw.LastIndexOf('/') + 1)..] switch
        {
            "watchlist" => null,
            "personality" => new { Extroversion = 50, Agreeableness = 50, Conscientiousness = 50, EmotionalStability = 50, Openness = 50, Ambition = 50, Loyalty = 50, Altruism = 50, Impulsivity = 50, RiskAversion = 50 },
            "break" => new { OtherNpcId = other },
            "action" => new { Action = 0 },
            _ => new { PowerId = "nao-existe" },
        };
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, (string Method, string Route, object? Body) order) =>
        client.SendAsync(new HttpRequestMessage(new HttpMethod(order.Method), order.Route) { Content = order.Body is null ? null : JsonContent.Create(order.Body) });

    [Fact]
    public async Task Every_order_waits_for_the_tick_in_progress()
    {
        var people = Host.Current.Npcs.Where(n => n.IsAlive).Take(2).ToList();
        var orders = Orders(people[0].Id.Value, people[1].Id.Value);
        Assert.True(orders.Count >= 9, $"só {orders.Count} rotas");
        using var client = Admin();
        foreach (var order in orders) await Send(client, order); // com o servidor quente, a ordem que não espera responde em poucos ms
        using HeldGate held = new(Gate);

        var sent = orders.Select(o => Send(client, o)).ToList();
        await Task.Delay(1_000);
        var early = orders.Zip(sent).Where(p => p.Second.IsCompleted).Select(p => $"{p.First.Method} {p.First.Route}").ToList();
        held.Dispose();
        var answers = await Task.WhenAll(sent);

        Assert.True(early.Count == 0, "mudaram o mundo sem esperar o passo: " + string.Join(", ", early));
        Assert.DoesNotContain(answers, a => a.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or >= HttpStatusCode.InternalServerError);
    }

    /// <summary>Com o relógio andando em outro fio, nenhuma ordem quebra o passo nem a leitura.</summary>
    [Fact]
    public async Task Orders_and_a_running_clock_do_not_trip_over_each_other()
    {
        var people = Host.Current.Npcs.Where(n => n.IsAlive).Take(2).ToList();
        var orders = Orders(people[0].Id.Value, people[1].Id.Value);
        using var client = Admin();
        using var stop = new CancellationTokenSource();
        long from = Host.Current.CurrentDate.TotalHours;
        var clock = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                lock (Gate) Host.Clock.Run(Host.Current, 1);
        });

        for (int round = 0; round < 10; round++)
            foreach (var answer in await Task.WhenAll(orders.Select(o => Send(client, o))))
                Assert.True(answer.StatusCode < HttpStatusCode.InternalServerError, $"{answer.RequestMessage!.RequestUri}: {answer.StatusCode}");
        await stop.CancelAsync();
        await clock;

        Assert.True(Host.Current.CurrentDate.TotalHours > from);
    }

    /// <summary>A mesma ordem, dada pela rota ou direto no motor na mesma hora, deixa o mesmo mundo.</summary>
    [Fact]
    public async Task An_order_by_the_route_leaves_the_same_world_as_in_the_engine()
    {
        WorldState twin;
        lock (Gate) twin = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(Host.Current));
        var who = Host.Current.Npcs.First(n => n.IsAlive).Id;
        var values = new LivingWorld.Simulation.Authoring.PersonalityValues(10, 20, 30, 40, 50, 60, 70, 80, 90, 15);

        var answer = await Admin().PutAsJsonAsync($"/authoring/npcs/{who.Value}/personality", values);
        var direct = factory.Services.GetRequiredService<LivingWorld.Simulation.Authoring.WorldAuthoringService>().RewritePersonality(twin, who, values);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.True(direct.IsSuccess);
        Assert.Equal(WorldSnapshot.CanonicalHash(twin), WorldSnapshot.CanonicalHash(Host.Current));
    }

    /// <summary>Segura a trava num fio só dele, como o laço do mundo (a trava é do fio que a pegou, e o teste muda de fio a cada espera).</summary>
    private sealed class HeldGate : IDisposable
    {
        private readonly ManualResetEventSlim _release = new();
        private readonly Thread _holder;

        public HeldGate(object gate)
        {
            using var taken = new ManualResetEventSlim();
            _holder = new Thread(() => { lock (gate) { taken.Set(); _release.Wait(); } });
            _holder.Start();
            taken.Wait();
        }

        public void Dispose()
        {
            _release.Set();
            _holder.Join();
        }
    }
}
