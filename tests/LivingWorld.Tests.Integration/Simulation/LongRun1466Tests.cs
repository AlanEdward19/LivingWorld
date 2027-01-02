using System.Net;
using System.Net.Http.Json;
using LivingWorld.Api.Realtime;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Simulation;

/// <summary>#1466: o laço num ritmo longo. O mundo é o mesmo do pulo; o que muda é quanto o laço segura o mundo de cada vez, quantas vezes mostra e
/// quantas grava.</summary>
public class LongRun1466Tests : IClassFixture<LivingWorldApiFactory>
{
    private const int Day = -2, Month = -4, Most = -6;
    private readonly LivingWorldApiFactory _factory;

    public LongRun1466Tests(LivingWorldApiFactory factory) => _factory = factory;

    /// <summary>Um relógio que anda a cada leitura: a máquina em que cada passo leva o mesmo tempo.</summary>
    private sealed class SteppingClock(double msPerRead) : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks += (long)(msPerRead * TimeSpan.TicksPerMillisecond);
    }

    private sealed record Bench(LivingWorldApiFactory Factory, TickLoopService Loop, SimulationHost Host, WorldHost Worlds)
    {
        public WorldState World => Worlds.Current;
        public T Of<T>() where T : notnull => Factory.Services.GetRequiredService<T>();
    }

    private Bench Start(TimeProvider clock, int rung, ulong seed, int people = 20, LivingWorldApiFactory? host = null) // cada teste com a sua semente: o disco guarda um mundo por semente
    {
        var factory = host ?? _factory;
        factory.ResetCanonicalWorld(seed, people);
        var bench = new Bench(factory, factory.Services.GetRequiredService<TickLoopService>(), factory.Services.GetRequiredService<SimulationHost>(), factory.Services.GetRequiredService<WorldHost>());
        bench.Loop.RunOneCycle(); // em pausa: assenta o que o teste anterior deixou
        bench.Loop.Clock = clock;
        bench.Host.ResetRhythmOverrides();
        bench.Host.SetObserverSpeed(rung);
        bench.Host.Resume();
        return bench;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_world_of_a_long_pace_is_the_world_of_the_skip()
    {
        var fast = Start(new SteppingClock(0.5), Most, 14661);
        var (_, leave) = fast.Of<RealtimeGateway>().SubscribeChannel(new VisualScope(VisualScopeKind.World, ""));
        while (fast.World.CurrentDate.TotalHours < 24 * 45) Assert.NotNull(fast.Loop.RunLongSlice());
        leave();
        long hours = fast.World.CurrentDate.TotalHours;
        string hash = WorldSnapshot.CanonicalHash(fast.World);

        using var other = new LivingWorldApiFactory(); // o mesmo mundo outra vez não cabe no disco em que o primeiro já está: os saves dele seriam recusados
        var skip = Start(TimeProvider.System, SimulationHost.SkipRung, 14661, host: other);
        Assert.Null(skip.Loop.RunLongSlice()); // o pulo de sempre segue um tick por ciclo
        while (skip.World.CurrentDate.TotalHours < hours) skip.Loop.RunOneCycle();

        Assert.Equal(hash, WorldSnapshot.CanonicalHash(skip.World));
    }

    [Fact]
    public void At_the_most_a_slice_holds_the_world_for_its_time_and_then_lets_the_requests_in()
    {
        var bench = Start(new SteppingClock(1), Most, 14662);
        bench.Loop.RunLongSlice(); // a primeira só acerta o relógio
        for (int slice = 0; slice < 5; slice++)
        {
            long before = bench.World.CurrentDate.TotalHours;
            double? rest = bench.Loop.RunLongSlice();
            Assert.Equal(bench.Loop.LongRun.BreathMs, rest);
            Assert.InRange(bench.World.CurrentDate.TotalHours - before, 2, bench.Loop.LongRun.SliceMs); // cada tick lê o relógio ao menos uma vez
        }
    }

    [Fact]
    public void A_pace_runs_what_it_asks_and_a_machine_that_stalled_does_not_run_after_the_lost_time()
    {
        var time = new ManualTimeProvider();
        var bench = Start(time, Day, 14663);
        void Run(int slices)
        {
            for (int i = 0; i < slices; i++)
            {
                time.Advance(TimeSpan.FromMilliseconds(10));
                Assert.NotNull(bench.Loop.RunLongSlice());
            }
        }
        Run(1);
        long from = bench.World.CurrentDate.TotalHours;
        Run(300);
        Assert.InRange(bench.World.CurrentDate.TotalHours - from, 71, 73); // 3 s a um dia por segundo
        Assert.InRange(bench.Loop.AchievedHoursPerSecond, 23, 25);

        from = bench.World.CurrentDate.TotalHours;
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.NotNull(bench.Loop.RunLongSlice());
        Assert.InRange(bench.World.CurrentDate.TotalHours - from, 1, 2);
    }

    [Fact]
    public void Who_watches_gets_a_few_updates_a_second_and_the_disk_a_save_now_and_then()
    {
        var time = new ManualTimeProvider();
        var bench = Start(time, Month, 14664);
        var library = bench.Of<SavedWorldLibrary>();
        var saved = library.Saved;
        var saves = new List<long>();
        library.Saved = (id, world) => { saves.Add(world.CurrentDate.TotalHours); saved?.Invoke(id, world); };
        try
        {
            bench.Loop.RunLongSlice();
            library.FinishDailySave(wait: true);
            saves.Clear();
            var (reader, leave) = bench.Of<RealtimeGateway>().SubscribeChannel(new VisualScope(VisualScopeKind.World, ""));
            long from = bench.World.CurrentDate.TotalHours;
            for (int i = 0; i < 200; i++) // 2 s: quase dois meses de mundo
            {
                time.Advance(TimeSpan.FromMilliseconds(10));
                bench.Loop.RunLongSlice();
            }
            library.FinishDailySave(wait: true);
            int shown = 0;
            while (reader.TryRead(out _)) shown++;
            leave();
            Assert.True(bench.World.CurrentDate.TotalHours - from > 24 * 45, "o teste não andou o mundo");
            Assert.InRange(shown, 6, 9); // 4 por segundo, não 24 por dia
            Assert.True(saves.Count <= 1, $"{saves.Count} gravações em 2 s");

            bench.Host.Pause(); // quem pausa acha no disco o que viu
            bench.Loop.RunOneCycle();
            library.FinishDailySave(wait: true);
            Assert.Equal(bench.World.CurrentDate.TotalHours, library.List().Single(w => w.WorldId == library.CurrentId).CurrentDate);
        }
        finally { library.Saved = saved; }
    }

    /// <summary>Trocar o mundo com acontecimentos por gravar não os leva para o registro do que entra: o número deles batia com o dos dele, e nenhum save seguinte entrava.</summary>
    [Fact]
    public void A_world_that_takes_the_place_of_another_is_saved_with_only_its_own_events()
    {
        var before = Start(new SteppingClock(0.5), Most, 14670);
        before.Of<BufferingWorldEventSink>().Record(new WorldEvent(5, WorldEventKind.Birth, "do mundo de antes"));

        var bench = Start(new ManualTimeProvider(), Month, 14671);
        var library = bench.Of<SavedWorldLibrary>();
        library.SaveNow(bench.World);
        Assert.Empty(library.Repository.LoadEvents(BranchId.Root));
    }

    [Fact]
    public void A_world_with_another_universe_is_saved_every_day_at_any_pace()
    {
        var time = new ManualTimeProvider();
        var bench = Start(time, Month, 14665);
        var library = bench.Of<SavedWorldLibrary>();
        var (saved, each) = (library.Saved, library.SavesEachDay);
        var days = new HashSet<long>();
        library.Saved = (_, world) => days.Add(world.CurrentDate.TotalHours);
        library.SavesEachDay = () => true;
        bench.World.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        try
        {
            for (int i = 0; i < 40; i++)
            {
                time.Advance(TimeSpan.FromMilliseconds(10));
                bench.Loop.RunLongSlice();
            }
            library.FinishDailySave(wait: true);
            Assert.True(days.Count >= bench.World.CurrentDate.TotalHours / 24 - 1, $"{days.Count} gravações em {bench.World.CurrentDate.TotalHours / 24} dias");
        }
        finally { (library.Saved, library.SavesEachDay) = (saved, each); }
    }

    [Fact]
    public async Task The_status_tells_the_paces_and_the_speed_the_loop_is_getting_and_a_rung_nobody_declared_is_refused()
    {
        var time = new ManualTimeProvider();
        var bench = Start(time, SimulationHost.SkipRung, 14666);
        var client = _factory.CreateAdminClient();
        var status = await Status(client);
        Assert.Equal([-2, -3, -4, -5, -6], status.LongPaces!.Select(p => p.Rung));
        Assert.Equal("1 ano/s", status.LongPaces![3].Label);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(-7))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/simulation/accelerate", new SetAcceleratedRequest(true, -7))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(-5))).StatusCode);

        for (int i = 0; i < 100; i++) // a máquina só dá uma fatia de um tick a cada 10 ms
        {
            time.Advance(TimeSpan.FromMilliseconds(10));
            bench.Loop.LongRun = new LongRunOptions { SliceMs = 0 };
            bench.Loop.RunLongSlice();
        }
        bench.Loop.LongRun = new LongRunOptions();
        status = await Status(client);
        Assert.Equal((-5, "Accelerated"), (status.Speed, status.Rhythm));
        Assert.InRange(status.AchievedHoursPerSecond!.Value, 90, 110); // o conseguido, não as 8640 horas do ano pedido
        Assert.Equal(status.AchievedHoursPerSecond.Value, status.LoopTicksPerSecond!.Value, 6);
    }

    [Fact]
    public async Task With_many_players_the_admin_still_runs_the_years()
    {
        var bench = Start(new ManualTimeProvider(), SimulationHost.SkipRung, 14667);
        var players = bench.Of<PlayerService>();
        var people = bench.World.Npcs.Where(n => n.IsAlive && n.ControllerId is null).Take(2).ToList();
        for (int i = 0; i < 2; i++) Assert.True(players.Incarnate(bench.World, people[i].Id, $"p{i}", PossessionMode.Full).IsSuccess);
        try
        {
            var client = _factory.CreateAdminClient();
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/simulation/accelerate", new SetAcceleratedRequest(true, -5))).StatusCode);
            var status = await Status(client);
            Assert.Equal((-5, 2), (status.Speed, status.PlayersPresent));
            Assert.NotNull(bench.Loop.RunLongSlice());
        }
        finally { for (int i = 0; i < 2; i++) players.Logout(bench.World, $"p{i}"); }
    }

    /// <summary>O admin acelera, o corpo de quem joga entra em perigo (velocidade 0) e o mundo para: quem olha vê a última hora, e o disco a tem.</summary>
    [Fact]
    public void When_the_players_body_stops_the_world_what_was_missing_is_shown_and_saved()
    {
        var time = new ManualTimeProvider();
        var bench = Start(time, SimulationHost.SkipRung, 14669);
        var (players, library, gateway) = (bench.Of<PlayerService>(), bench.Of<SavedWorldLibrary>(), bench.Of<RealtimeGateway>());
        Assert.True(players.Incarnate(bench.World, bench.World.Npcs.First(n => n.IsAlive && n.ControllerId is null).Id, "p", PossessionMode.Full).IsSuccess);
        var (reader, leave) = gateway.SubscribeChannel(new VisualScope(VisualScopeKind.World, ""));
        try
        {
            bench.Host.SetAccelerated(true, Month);
            for (int i = 0; i < 7; i++) // para entre dois envios e longe da gravação
            {
                time.Advance(TimeSpan.FromMilliseconds(10));
                bench.Loop.RunLongSlice();
            }
            library.FinishDailySave(wait: true);
            long at = bench.World.CurrentDate.TotalHours;
            long OnDisk() => library.List().Single(w => w.WorldId == library.CurrentId).CurrentDate;
            Assert.NotEqual(at, OnDisk()); // senão o teste não prova nada
            while (reader.TryRead(out _)) { }

            bench.Host.SetPlayerSpeed(0);
            for (int i = 0; i < 3; i++)
            {
                time.Advance(TimeSpan.FromMilliseconds(10));
                if (bench.Loop.RunLongSlice() is null) bench.Loop.RunOneCycle();
            }
            library.FinishDailySave(wait: true);

            Assert.Equal(at, bench.World.CurrentDate.TotalHours);
            Assert.True(reader.TryRead(out _), "ninguém viu onde o mundo parou");
            Assert.Equal(at, OnDisk());
            Assert.True(bench.Loop.AchievedHoursPerSecond == 0, "a régua segue dizendo a velocidade de antes");
        }
        finally
        {
            leave();
            bench.Host.ResetRhythmOverrides();
            players.Logout(bench.World, "p");
        }
    }

    /// <summary>O laço de verdade no máximo, sem descanso pedido: cada pedido entra na folga entre duas fatias.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task While_the_world_runs_as_fast_as_it_can_the_api_answers()
    {
        var bench = Start(TimeProvider.System, Most, 14668, people: 100);
        var client = _factory.CreateAdminClient();
        await bench.Loop.StartAsync(CancellationToken.None);
        try
        {
            long from = bench.World.CurrentDate.TotalHours;
            for (int i = 0; i < 25; i++)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10)); // folga de máquina ocupada; sem a folga do laço, espera sem fim
                (await client.GetAsync("/npcs", limit.Token)).EnsureSuccessStatusCode(); // tranca o mundo, como quem joga
            }
            Assert.True(bench.World.CurrentDate.TotalHours - from > 24, "o laço não correu");
        }
        finally
        {
            bench.Host.Pause();
            await bench.Loop.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<SimulationStatusResponse> Status(HttpClient client) => (await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status"))!;
}
