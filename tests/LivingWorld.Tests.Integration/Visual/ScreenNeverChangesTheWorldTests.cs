using System.Net;
using System.Text;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.World;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#921: as rotas que projetam leem o mundo parado, sob a mesma trava do laço de tick: a leitura liga índices que o motor mantém, e ver a tela não pode mudar o mundo.</summary>
public class ScreenNeverChangesTheWorldTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    [Theory]
    [InlineData("/visual/subscribe?scope=World&mode=Spectator")]
    [InlineData("/visual/subscribe?scope=City&refId={city}&mode=Spectator")]
    [InlineData("/visual/sse?scope=City&refId={city}&mode=Spectator")]
    [InlineData("/visual/ws?scope=City&refId={city}&mode=Spectator")]
    [InlineData("/npcs/1")]
    [InlineData("POST /npcs/1/materialize")]
    public async Task A_route_that_reads_the_world_waits_for_the_tick_to_end(string route)
    {
        route = route.Replace("{city}", factory.Services.GetRequiredService<WorldHost>().Current.Cities[0].Id.ToString(), StringComparison.Ordinal);
        await Read(route); // aquecida: sem a trava, a segunda leitura leva milissegundos
        var gate = factory.Services.GetRequiredService<SavedWorldLibrary>().Gate;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var tick = new Thread(() => { lock (gate) { held.Set(); release.Wait(); } });
        tick.Start();
        held.Wait();
        var read = Task.Run(() => Read(route));
        bool early;
        try { early = await Task.WhenAny(read, Task.Delay(700)) == read; }
        finally { release.Set(); }
        await read.WaitAsync(TimeSpan.FromSeconds(30));
        tick.Join();

        Assert.False(early, $"{route} leu o mundo no meio do tick");
    }

    /// <summary>Lê a rota até o primeiro quadro inteiro.</summary>
    private async Task Read(string route)
    {
        if (route.StartsWith("/visual/ws", StringComparison.Ordinal))
        {
            using var socket = await factory.Server.CreateWebSocketClient().ConnectAsync(new Uri("ws://localhost" + route), CancellationToken.None);
            var first = await socket.ReceiveAsync(new byte[1024], CancellationToken.None);
            Assert.True(first.Count > 0);
            return;
        }
        bool post = route.StartsWith("POST ", StringComparison.Ordinal);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, post ? route[5..] : route);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(), Encoding.UTF8);
        Assert.False(string.IsNullOrEmpty(await reader.ReadLineAsync()));
    }

    /// <summary>Dez dias com quatro telas lendo sem parar, em paralelo ao motor: o mesmo mundo de quando ninguém olha.</summary>
    [Fact]
    public async Task Screens_reading_while_the_engine_runs_leave_the_same_world()
    {
        const int Ticks = 240;
        using var quiet = new LivingWorldApiFactory();
        var alone = Start(quiet);
        for (int i = 0; i < Ticks; i++) alone.Loop.RunOneCycle();

        var (host, loop) = Start(factory);
        string city = host.Current.Cities[0].Id.ToString();
        using var done = new CancellationTokenSource();
        int reads = 0;
        var screens = Enumerable.Range(0, 4).Select(i => Task.Run(async () =>
        {
            while (!done.IsCancellationRequested)
            {
                await Read(i % 2 == 0 ? $"/visual/subscribe?scope=City&refId={city}&mode=Spectator" : "/visual/subscribe?scope=World&mode=Spectator");
                Interlocked.Increment(ref reads);
            }
        })).ToArray();
        for (int i = 0; i < Ticks; i++)
        {
            loop.RunOneCycle();
            int before = Volatile.Read(ref reads);
            if (i % 8 == 0) SpinWait.SpinUntil(() => Volatile.Read(ref reads) > before, 5_000); // as telas leem entre os ticks e durante eles
        }
        done.Cancel();
        await Task.WhenAll(screens);

        Assert.True(reads > 20, $"pouca prova: {reads} leituras");
        Assert.Equal(alone.Host.Current.CurrentDate.TotalHours, host.Current.CurrentDate.TotalHours);
        Assert.Equal(WorldSnapshot.CanonicalHash(alone.Host.Current), WorldSnapshot.CanonicalHash(host.Current));

        static (WorldHost Host, TickLoopService Loop) Start(LivingWorldApiFactory api)
        {
            api.ResetCanonicalWorld(seed: 4, initialPopulation: 60);
            api.Services.GetRequiredService<SimulationHost>().Resume();
            return (api.Services.GetRequiredService<WorldHost>(), api.Services.GetRequiredService<TickLoopService>());
        }
    }
}
