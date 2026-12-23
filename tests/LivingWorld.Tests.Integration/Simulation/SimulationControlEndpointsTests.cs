using System.Net;
using System.Net.Http.Json;
using LivingWorld.Api.Simulation;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Simulation;

/// <summary>Fase 15.1, T1 (VTT2-27..30): <c>POST /simulation/pause|resume|speed|step</c> e
/// <c>GET /simulation/status</c> como tradução fina sobre <see cref="SimulationHost"/>. Factory
/// própria — <c>advance-year</c> / step mutam o relógio e o mundo; não pode compartilhar a
/// coleção de endpoints.</summary>
public class SimulationControlEndpointsTests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;

    public SimulationControlEndpointsTests(LivingWorldApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Pause_marks_status_as_paused()
    {
        var client = _factory.CreateAdminClient();

        var pauseResponse = await client.PostAsync("/simulation/pause", null);
        Assert.Equal(HttpStatusCode.OK, pauseResponse.StatusCode);

        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        Assert.True(status!.IsPaused);
        Assert.Equal(_factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.TotalMilliseconds, status.AtMs);
        Assert.Equal(_factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.Year, status.Year);
    }

    [Fact]
    public async Task Resume_clears_paused_status()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/pause", null);

        var resumeResponse = await client.PostAsync("/simulation/resume", null);
        Assert.Equal(HttpStatusCode.OK, resumeResponse.StatusCode);

        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        Assert.False(status!.IsPaused);
    }

    [Fact]
    public async Task Status_shows_the_rhythm_right_after_a_player_takes_a_body_without_waiting_for_the_next_loop_cycle()
    {
        var client = _factory.CreateAdminClient();
        var host = _factory.Services.GetRequiredService<SimulationHost>();
        var worldHost = _factory.Services.GetRequiredService<WorldHost>();
        var players = _factory.Services.GetRequiredService<LivingWorld.Simulation.Players.PlayerService>();
        host.ResetRhythmOverrides();
        var npc = worldHost.Current.Npcs.First(n => n.IsAlive && n.ControllerId is null);

        Assert.True(players.Incarnate(worldHost.Current, npc.Id, "p-256", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        players.Logout(worldHost.Current, "p-256");

        Assert.Equal(("RealTime", 1), (status!.Rhythm, status.PlayersPresent)); // #256: o ritmo de quem conduz, já no status da próxima leitura
    }

    /// <summary>#691: o admin que avança o relógio espera antes, sem segurar o portão, o que um universo parado vive hoje (com ele preso, a fatia não acabaria).</summary>
    [Theory]
    [InlineData("/simulation/step")]
    [InlineData("/simulation/advance-year")]
    public async Task Admin_advance_settles_the_parked_universe_before_taking_the_gate(string route)
    {
        var client = _factory.CreateAdminClient();
        var library = _factory.Services.GetRequiredService<LivingWorld.Api.World.SavedWorldLibrary>();
        var world = _factory.Services.GetRequiredService<WorldHost>().Current;
        await client.PostAsync("/simulation/pause", null);
        long before = world.CurrentDate.TotalMilliseconds;
        var settling = library.Settling;
        var seen = new List<(bool Held, long AtMs)>();
        library.Settling = () => seen.Add((Monitor.IsEntered(library.Gate), world.CurrentDate.TotalMilliseconds));
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(route, null)).StatusCode);
        }
        finally { library.Settling = settling; }
        Assert.Equal([(false, before)], seen);
        Assert.True(world.CurrentDate.TotalMilliseconds > before);
    }

    [Fact]
    public async Task Speed_with_a_positive_value_updates_ticks_per_second()
    {
        var client = _factory.CreateAdminClient();

        var response = await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(4.0));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        Assert.Equal(4.0, status!.TicksPerSecond);
    }

    [Fact]
    public async Task Speed_with_a_non_positive_value_returns_400_and_does_not_change_ticks_per_second()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(2.0));

        var response = await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(0.0));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        Assert.Equal(2.0, status!.TicksPerSecond);
    }

    [Fact]
    public async Task Step_while_paused_advances_the_world_clock_by_exactly_one_tick()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/pause", null);

        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var before = world.CurrentDate.TotalHours;

        var response = await client.PostAsync("/simulation/step", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before + 1, world.CurrentDate.TotalHours);
        var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
        Assert.Equal((before + 1) * 3_600_000, status!.AtMs);
        Assert.Equal(world.CurrentDate.Year, status.Year);
    }

    [Fact]
    public async Task Step_while_running_returns_409_and_does_not_advance_the_clock()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/resume", null);

        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var before = world.CurrentDate.TotalHours;

        var response = await client.PostAsync("/simulation/step", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, world.CurrentDate.TotalHours);
    }

    [Fact]
    public async Task Advance_year_while_paused_runs_exactly_one_calendar_year()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/pause", null);

        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var before = world.CurrentDate.TotalHours;

        var response = await client.PostAsync("/simulation/advance-year", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before + world.Calendar.HoursPerYear, world.CurrentDate.TotalHours);
    }

    [Fact]
    public async Task Advance_year_while_running_returns_409_without_advancing_the_clock()
    {
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/resume", null);

        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var before = world.CurrentDate.TotalHours;

        var response = await client.PostAsync("/simulation/advance-year", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, world.CurrentDate.TotalHours);
    }

    [Fact]
    public async Task Pause_resume_and_speed_calls_never_change_the_canonical_hash()
    {
        using var scope = _factory.Services.CreateScope();
        var world = scope.ServiceProvider.GetRequiredService<WorldState>();
        var hashBefore = WorldSnapshot.CanonicalHash(world);

        var client = _factory.CreateAdminClient();
        for (int i = 0; i < 3; i++)
        {
            await client.PostAsync("/simulation/pause", null);
            await client.PostAsync("/simulation/resume", null);
            await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(2.0 + i));
        }

        Assert.Equal(hashBefore, WorldSnapshot.CanonicalHash(world));
    }

    [Fact]
    public async Task Step_and_advance_year_publish_a_delta_to_subscribers()
    {
        var gateway = _factory.Services.GetRequiredService<LivingWorld.Api.Realtime.RealtimeGateway>();
        var scope = new LivingWorld.Api.Visual.Scope.VisualScope(LivingWorld.Api.Visual.Scope.VisualScopeKind.World, "");
        var (reader, unsubscribe) = gateway.SubscribeChannel(scope);
        var cityId = _factory.Services.GetRequiredService<WorldHost>().Current.ActiveCities().First().Id;
        var cityScope = new LivingWorld.Api.Visual.Scope.VisualScope(LivingWorld.Api.Visual.Scope.VisualScopeKind.City, cityId.ToString());
        var (cityReader, cityUnsubscribe) = gateway.SubscribeChannel(cityScope);
        var client = _factory.CreateAdminClient();
        await client.PostAsync("/simulation/pause", null);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/simulation/step", null)).StatusCode);
            Assert.True(reader.TryRead(out var afterStep), "step publica um delta para quem assina");
            Assert.Equal(afterStep!.FromCursor.Sequence + 1, afterStep.ToCursor.Sequence);

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/simulation/advance-year", null)).StatusCode);
            Assert.True(reader.TryRead(out var afterYear), "advance-year publica um delta para quem assina");
            Assert.Equal(afterStep.ToCursor.Sequence + 1, afterYear!.ToCursor.Sequence);
            Assert.True(cityReader.TryRead(out var cityAfterStep), "o escopo Cidade também recebe o delta do step");
            Assert.Equal(cityScope.ScopeKey, cityAfterStep!.ToCursor.ScopeKey);
            Assert.Equal(cityAfterStep.FromCursor.Sequence + 1, cityAfterStep.ToCursor.Sequence);
            Assert.True(cityReader.TryRead(out var cityAfterYear), "e o do advance-year");
            Assert.Equal(cityAfterStep.ToCursor.Sequence + 1, cityAfterYear!.ToCursor.Sequence);
        }
        finally
        {
            unsubscribe();
            cityUnsubscribe();
            await client.PostAsync("/simulation/resume", null);
        }
    }

    [Fact]
    public async Task Clock_controls_without_the_admin_token_are_403_and_change_nothing()
    {
        var anonymous = _factory.CreateClient();
        var host = _factory.Services.GetRequiredService<SimulationHost>();
        host.Resume();
        double speed = host.TicksPerSecond;

        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsync("/simulation/pause", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsync("/simulation/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(9.0))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsync("/simulation/step", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.PostAsync("/simulation/advance-year", null)).StatusCode);

        Assert.False(host.IsPaused);
        Assert.Equal(speed, host.TicksPerSecond);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/simulation/status")).StatusCode); // leitura segue aberta
    }

    [Fact]
    public async Task Pause_from_the_client_route_ends_only_for_a_silent_client_and_is_audited()
    {
        var client = _factory.CreateAdminClient();
        var host = _factory.Services.GetRequiredService<SimulationHost>();

        await client.PostAsync("/simulation/pause", null);

        Assert.Equal((SimulationHost.SilentClientHours, true), (host.AdminPause!.MaxTicks, host.AdminPause.WhileSignalled)); // #1033
        var audit = await client.GetFromJsonAsync<List<LivingWorld.Infrastructure.Records.AdminAuditRecord>>("/admin/audit");
        Assert.Contains(audit!, a => a.Action == "world.pause");
        await client.PostAsync("/simulation/resume", null);
    }

    /// <summary>#1033: quem observa pausa e o mundo fica parado enquanto o jogo dele estiver aberto, em qualquer velocidade do laço: as 168 voltas de
    /// antes passavam em 2 min 48 s (8 s a 20 por segundo). Quem solta é ele.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(60)]
    public async Task The_pause_of_who_watches_lasts_until_they_resume_at_any_loop_speed(int ticksPerSecond)
    {
        using var factory = new LivingWorldApiFactory();
        var (client, host, loop, time) = Paused(factory);
        await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(ticksPerSecond));
        await client.PostAsync("/simulation/pause", null);
        long at = factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.TotalMilliseconds;

        for (int minute = 0; minute < 180; minute++) // três horas reais, com o cliente lendo o status
        {
            RunFor(loop, time, TimeSpan.FromSeconds(1.0 / ticksPerSecond), 60 * ticksPerSecond);
            var status = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
            Assert.True(status!.IsPaused, $"minuto {minute} a {ticksPerSecond} voltas por segundo");
        }
        Assert.Equal(at, factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.TotalMilliseconds);

        await client.PostAsync("/simulation/resume", null);
        Assert.False(host.IsPaused);
        loop.RunOneCycle();
        Assert.True(factory.Services.GetRequiredService<WorldHost>().Current.CurrentDate.TotalMilliseconds > at, "retomado, o mundo anda");
    }

    /// <summary>#1033: o cliente que caiu não prende o mundo dos outros: uma hora real sem sinal de quem tem o relógio solta a pausa, com o mesmo
    /// prazo a 1, 20 ou 60 voltas por segundo. Quem só olha, sem o relógio, não segura a pausa de ninguém.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(60)]
    public async Task A_client_that_vanished_frees_the_world_after_one_real_hour_of_silence(int ticksPerSecond)
    {
        using var factory = new LivingWorldApiFactory();
        var (client, host, loop, time) = Paused(factory);
        await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(ticksPerSecond));
        await client.PostAsync("/simulation/pause", null);
        var step = TimeSpan.FromSeconds(1.0 / ticksPerSecond);
        RunFor(loop, time, step, 50 * 60 * ticksPerSecond);
        await client.GetAsync("/simulation/status"); // o último sinal
        RunFor(loop, time, step, 1);
        var silent = time.Elapsed;

        RunFor(loop, time, step, 59 * 60 * ticksPerSecond);
        Assert.True((await factory.CreateClient().GetFromJsonAsync<SimulationStatusResponse>("/simulation/status"))!.IsPaused); // sem token: não é sinal
        while (host.IsPaused && time.Elapsed - silent < TimeSpan.FromHours(2)) RunFor(loop, time, step, 1);

        Assert.InRange((time.Elapsed - silent).TotalSeconds, 3599, 3602);
        var audit = await client.GetFromJsonAsync<List<LivingWorld.Infrastructure.Records.AdminAuditRecord>>("/admin/audit");
        Assert.Contains(audit!, a => a.Action == "world.pause-expired");
    }

    /// <summary>#1033: o laço de menos de uma volta por minuto não estica o prazo: 1 h real é 1 h, com a sobra de uma volta.</summary>
    [Theory]
    [InlineData(0.01)]
    [InlineData(0.02)]
    public async Task A_loop_slower_than_one_cycle_a_minute_keeps_the_hour(double ticksPerSecond)
    {
        using var factory = new LivingWorldApiFactory();
        var (client, host, loop, time) = Paused(factory);
        await client.PostAsJsonAsync("/simulation/speed", new SetSpeedRequest(ticksPerSecond));
        await client.PostAsync("/simulation/pause", null);
        var step = TimeSpan.FromSeconds(1.0 / ticksPerSecond);
        RunFor(loop, time, step, 1);
        var from = time.Elapsed;

        while (host.IsPaused && time.Elapsed - from < TimeSpan.FromHours(3)) RunFor(loop, time, step, 1);

        Assert.InRange((time.Elapsed - from).TotalSeconds, 3600, 3600 + step.TotalSeconds);
    }

    /// <summary>#1033: dois jogos com o relógio: o que pausou some e o outro segue lendo o status, e a pausa fica; quando o segundo some, a hora
    /// de silêncio conta do último sinal dele.</summary>
    [Fact]
    public async Task With_two_clients_the_pause_lasts_while_one_of_them_is_there()
    {
        using var factory = new LivingWorldApiFactory();
        var (first, host, loop, time) = Paused(factory);
        var second = factory.CreateAdminClient();
        await first.PostAsync("/simulation/pause", null); // e o primeiro some

        for (int minute = 0; minute < 150; minute++)
        {
            RunFor(loop, time, TimeSpan.FromSeconds(1), 60);
            Assert.True((await second.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status"))!.IsPaused, $"minuto {minute}");
        }

        RunFor(loop, time, TimeSpan.FromSeconds(1), 1); // o laço vê o último sinal do segundo
        RunFor(loop, time, TimeSpan.FromSeconds(1), 3599);
        Assert.True(host.IsPaused);
        RunFor(loop, time, TimeSpan.FromSeconds(1), 1);
        Assert.False(host.IsPaused);
    }

    /// <summary>#1033: a máquina dormiu a noite toda com o jogo pausado: ao acordar, o cliente ainda não leu o status e a pausa segue.</summary>
    [Fact]
    public async Task A_night_asleep_does_not_end_the_pause()
    {
        using var factory = new LivingWorldApiFactory();
        var (client, host, loop, time) = Paused(factory);
        await client.PostAsync("/simulation/pause", null);
        RunFor(loop, time, TimeSpan.FromSeconds(1), 10);

        time.Advance(TimeSpan.FromHours(9));
        RunFor(loop, time, TimeSpan.FromSeconds(1), 30);

        Assert.True(host.IsPaused);
    }

    private static (HttpClient Client, SimulationHost Host, TickLoopService Loop, ManualTimeProvider Time) Paused(LivingWorldApiFactory factory)
    {
        var client = factory.CreateAdminClient();
        var time = new ManualTimeProvider();
        var loop = factory.Services.GetRequiredService<TickLoopService>();
        loop.Clock = time;
        return (client, factory.Services.GetRequiredService<SimulationHost>(), loop, time);
    }

    private static void RunFor(TickLoopService loop, ManualTimeProvider time, TimeSpan step, int cycles)
    {
        for (int i = 0; i < cycles; i++)
        {
            time.Advance(step);
            loop.RunOneCycle();
        }
    }

    /// <summary>#535 (AD-391): o observador anda na mesma régua do jogador: o status diz as velocidades do mundo, o degrau em vigor e as horas
    /// por segundo do pulo; escolher um degrau é do admin, validado pela lista do motor, e "1×" vira tempo real (Δ de 50 ms) sem ninguém jogando.</summary>
    [Fact]
    public async Task The_observer_picks_a_rung_of_the_same_time_ruler_and_the_status_tells_it()
    {
        var client = _factory.CreateAdminClient();
        var host = _factory.Services.GetRequiredService<SimulationHost>();
        host.ResetRhythmOverrides();
        try
        {
            var idle = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
            Assert.Equal([1, 3, 10, 60, 300], idle!.Speeds);
            Assert.Equal(SimulationHost.SkipRung, idle.Speed); // ritmo rápido ocioso (uma hora por tick): é o pulo, não "1×"
            Assert.True(idle.SkipHoursPerSecond >= 8.0);

            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(2))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await _factory.CreateClient().PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(1))).StatusCode);
            Assert.Null(host.ObserverSpeed);

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(1))).StatusCode);
            var real = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
            Assert.Equal((1, "RealTime", 50), (real!.Speed, real.Rhythm, real.TickDeltaMs));
            Assert.Equal(1000.0, real.TickDeltaMs * real.LoopTicksPerSecond!.Value, 3); // 1 s de jogo por segundo real

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/simulation/observer-speed", new SetObserverSpeedRequest(SimulationHost.SkipRung))).StatusCode);
            var skip = await client.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status");
            Assert.Equal((SimulationHost.SkipRung, "Accelerated"), (skip!.Speed, skip.Rhythm));
            var audit = await client.GetFromJsonAsync<List<LivingWorld.Infrastructure.Records.AdminAuditRecord>>("/admin/audit");
            Assert.Contains(audit!, a => a.Action == "world.observer-speed");
        }
        finally
        {
            host.ResetRhythmOverrides();
        }
    }
}
