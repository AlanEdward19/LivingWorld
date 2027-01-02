using LivingWorld.Api.Admin;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Simulation;

public sealed record SetSpeedRequest(double TicksPerSecond);

/// <summary>Duração do tick do mundo em milissegundos de mundo (ADR-0050): divide a hora (1 a 3.600.000; 50 serve).</summary>
/// AD-197c: o Δ do admin fica fixo acima do ritmo automático; <c>0</c> devolve o Δ ao ritmo do mundo.
public sealed record SetTickDeltaRequest(int DeltaMs, bool FollowRun = false);

/// <summary>AD-197c: o admin acelera o mundo (uma hora por tick), com ou sem jogador.</summary>
/// #1466: <paramref name="Rung"/> é o ritmo longo (o <c>rung</c> de <see cref="LongPaceView"/>); sem ele, o do pulo.
public sealed record SetAcceleratedRequest(bool On, int? Rung = null);

/// <summary>#1466: um ritmo longo da régua: o degrau, o nome e as horas de mundo por segundo que ele pede (nulo = o máximo da máquina).</summary>
public sealed record LongPaceView(int Rung, string Label, double? HoursPerSecond);

/// <summary>#535 (AD-391): o degrau da régua do tempo que o observador escolhe: uma velocidade da lista do mundo (vezes o tempo real) ou −1, o
/// pulo; #1466: ou um ritmo longo (−2, −3…); nulo devolve o mundo ao ritmo ocioso dele.</summary>
public sealed record SetObserverSpeedRequest(int? Speed);

/// <summary><see cref="AtMs"/> é o instante do mundo em milissegundos (ADR-0050); <see cref="TickDeltaMs"/>, a duração do tick em
/// vigor.</summary>
/// AD-197c: <see cref="Rhythm"/> é o modo do relógio (Fast, RealTime, Accelerated, Manual), <see cref="LoopTicksPerSecond"/> a
/// velocidade do laço nesse modo, <see cref="TimeScale"/> a escala do mundo com jogador e <see cref="PlayersPresent"/> quantos jogam.
/// #535 (AD-391): a régua do tempo, a mesma em todo modo: <see cref="Speeds"/> (vezes o tempo real; 1× = 1 s de jogo por s), o degrau em
/// vigor <see cref="Speed"/> (−1 = o pulo, em horas por segundo) e quantas horas por segundo o pulo corre (<see cref="SkipHoursPerSecond"/>).
/// #1466: <see cref="LongPaces"/> são os degraus depois do pulo e <see cref="AchievedHoursPerSecond"/>, as horas de mundo por segundo que o laço está
/// conseguindo de fato (nulo antes da primeira medida ou parado). Num ritmo longo, <see cref="LoopTicksPerSecond"/> é o conseguido, não o pedido.
/// <see cref="Advance"/>: a fase do «avançar até» (waiting, running, paused, done), nula sem nenhum.
/// ADR-0050 (adendo): <see cref="AwaitsEntry"/>: o tempo está parado porque ninguém entrou no mundo ainda (o jogo está no menu).
/// #912: <see cref="Incursion"/> é verdadeiro enquanto este mundo colide com outro, e nulo fora disso.
public sealed record SimulationStatusResponse(
    bool IsPaused, double TicksPerSecond, long AtMs, long Year, int TickDeltaMs,
    string? PausedBy = null, string? PauseReason = null, long? PausedAtTick = null, long? PauseMaxTicks = null,
    string? Rhythm = null, double? LoopTicksPerSecond = null, double? TimeScale = null, int? PlayersPresent = null, bool? Accelerated = null, int? PlayerSpeed = null,
    IReadOnlyList<int>? Speeds = null, int? Speed = null, double? SkipHoursPerSecond = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? WorldScale = null, bool? Incursion = null,
    IReadOnlyList<LongPaceView>? LongPaces = null, double? AchievedHoursPerSecond = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Advance = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? AwaitsEntry = null);

/// <summary>Tradução fina de <see cref="SimulationHost"/> sobre HTTP. Pausa, retomada, velocidade, passo e avanço de ano
/// mexem no relógio de todo o branch, então são exclusivos do admin (ADR-0015): exigem <c>X-Admin-Token</c>, vão para a
/// auditoria. A pausa dura até quem a pediu continuar (#1033): ler o <c>status</c> com o token é o sinal de que o cliente está lá, e só
/// <see cref="SimulationHost.SilentClientHours"/> h reais sem nenhum a soltam. Só <c>status</c> é aberto. <c>step</c> só faz sentido pausado (409 caso contrário) e avança o mundo canônico chamando
/// <see cref="WorldClock.Tick"/> diretamente, o mesmo relógio que o loop de tempo real dirige.</summary>
public static class SimulationControlEndpoints
{
    public static void MapSimulationControlEndpoints(this WebApplication app)
    {
        app.MapPost("/simulation/pause", (HttpContext http, IConfiguration config, AdminAuditStore audit, SimulationHost host, WorldHost worldHost) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);

            long tick = worldHost.Current.CurrentDate.TotalHours;
            long cap = SimulationHost.SilentClientHours;
            host.PauseFor(access.Actor, "pausa pelo cliente", cap, tick, whileSignalled: true);
            audit.Append(BranchId.Root, tick, access.Actor, "world.pause", "world", $"reason=pausa pelo cliente;maxTicks={cap}");
            return Results.Ok();
        });

        // ADR-0050 (adendo): quem entra no mundo só para olhar. Não é ordem de tempo: uma pausa em vigor fica, e por isso não pede o token
        app.MapPost("/simulation/enter", (SimulationHost host, SavedWorldLibrary library) =>
        {
            lock (library.Gate) host.Enter();
            return Results.Ok();
        });

        app.MapPost("/simulation/resume", (HttpContext http, IConfiguration config, AdminAuditStore audit, SimulationHost host, WorldHost worldHost) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);

            host.Resume();
            audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.resume", "world", "");
            return Results.Ok();
        });

        app.MapPost("/simulation/speed", (HttpContext http, IConfiguration config, AdminAuditStore audit, SetSpeedRequest request, SimulationHost host, WorldHost worldHost) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (request.TicksPerSecond <= 0)
                return Results.BadRequest("Velocidade deve ser positiva.");

            host.SetSpeed(request.TicksPerSecond);
            audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.speed", "world", $"ticksPerSecond={request.TicksPerSecond}");
            return Results.Ok();
        });

        // ADR-0050: troca a duração do tick (Δ) do mundo; vai para o registro do jogador para o replay
        app.MapPost("/simulation/tick-delta", (HttpContext http, IConfiguration config, AdminAuditStore audit, SetTickDeltaRequest request,
            LivingWorld.Api.Players.PlayerCommandGateway gateway, WorldHost worldHost, SimulationHost host) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (request.DeltaMs == 0) // AD-197c: volta ao ritmo do mundo
            {
                host.SetManualDelta(null);
                audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.tick-delta", "world", "deltaMs=auto");
                return Results.Ok(new { tickDeltaMs = 0 });
            }
            var reply = gateway.SetTickDelta(access.Actor, request.DeltaMs);
            if (!reply.Ok) return Results.BadRequest(reply.Error);
            host.SetManualDelta(request.DeltaMs, request.FollowRun);
            audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.tick-delta", "world",
                $"deltaMs={request.DeltaMs}");
            return Results.Ok(reply.Body);
        });

        app.MapPost("/simulation/step", (HttpContext http, IConfiguration config, AdminAuditStore audit, SimulationHost host, WorldHost worldHost, TickLoopService loop, SavedWorldLibrary library,
            LivingWorld.Api.Players.PlayerCommandGateway gateway) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            library.Settling?.Invoke(); // #691: o que um universo parado vive hoje acaba antes
            lock (library.Gate)
            {
                if (!host.IsPaused && !host.AwaitsEntry)
                    return Results.Conflict("Step só é permitido com a simulação pausada.");
                if (library.Waits?.Invoke() == true)
                    return Results.Conflict(LivingWorld.Api.Multiverse.MultiverseService.BusyError);

                // AD-197c: o passo entra no registro do jogador (o replay o reproduz); uma hora, como sempre
                var reply = gateway.Advance(access.Actor, 1, LivingWorld.Domain.Shared.WorldMillis.HourTick);
                if (!reply.Ok) return Results.BadRequest(reply.Error);
                loop.PublishDeltas();
                audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.step", "world", "");
                return Results.Ok();
            }
        });

        app.MapPost("/simulation/advance-year", (HttpContext http, IConfiguration config, AdminAuditStore audit, SimulationHost host, WorldHost worldHost, TickLoopService loop, SavedWorldLibrary library,
            LivingWorld.Api.Players.PlayerCommandGateway gateway) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            library.Settling?.Invoke(); // #691: o que um universo parado vive hoje acaba antes
            lock (library.Gate)
            {
                if (!host.IsPaused && !host.AwaitsEntry)
                    return Results.Conflict("Avanço anual só é permitido com a simulação pausada.");
                if (library.Waits?.Invoke() == true)
                    return Results.Conflict(LivingWorld.Api.Multiverse.MultiverseService.BusyError);

                // #695: com linhas do tempo, o ano vai mês a mês e cada virada fica gravada: dá para voltar a ela
                var calendar = worldHost.Current.Calendar;
                bool lines = worldHost.Current.Multiverse is not null;
                long left = calendar.HoursPerYear, started = worldHost.Current.CurrentDate.TotalHours;
                bool byDay = lines && worldHost.Current.AliveNpcIndex.Alive.Any(n => n.ControllerId is not null); // #870: quem é conduzido pode partir numa virada de dia
                while (left > 0 && library.Leaving?.Invoke() != true)
                {
                    long now = worldHost.Current.CurrentDate.TotalHours; // até a virada, e não um mês contado de agora: só a virada a poda guarda
                    long stretch = lines ? Math.Min(left, calendar.HoursPerMonth - now % calendar.HoursPerMonth) : left;
                    if (byDay) stretch = Math.Min(stretch, calendar.HoursPerDay - now % calendar.HoursPerDay);
                    var reply = gateway.Advance(access.Actor, stretch, LivingWorld.Domain.Shared.WorldMillis.HourTick);
                    if (!reply.Ok) return Results.BadRequest(reply.Error);
                    if (lines && (stretch == left || (now + stretch) % calendar.HoursPerMonth == 0)) library.Save(worldHost.Current);
                    left -= stretch;
                }
                loop.PublishDeltas();
                audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.advance-year", "world", left > 0 ? $"hours={calendar.HoursPerYear - left}" : "");
                return Results.Ok(new { hours = worldHost.Current.CurrentDate.TotalHours - started, leaving = left > 0 });
            }
        });

        // AD-197c: o admin acelera o mundo sempre (com ou sem jogador): uma hora por tick até desligar
        app.MapPost("/simulation/accelerate", (HttpContext http, IConfiguration config, AdminAuditStore audit, SetAcceleratedRequest request,
            SimulationHost host, WorldHost worldHost) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (request.Rung is { } rung && !IsLongRung(worldHost.Current, rung) && rung != SimulationHost.SkipRung)
                return Results.BadRequest($"rung: {Rungs(worldHost.Current)}");
            host.SetAccelerated(request.On, request.Rung ?? SimulationHost.SkipRung);
            audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.accelerate", "world",
                request.Rung is null ? $"on={request.On}" : $"on={request.On};rung={request.Rung}");
            return Results.Ok(new { accelerated = request.On });
        });

        // #535 (AD-391): o observador escolhe o degrau da régua do tempo (a mesma do jogador): uma velocidade da lista do mundo, −1 (o pulo) ou
        // nulo (o ritmo ocioso do mundo). Mexe no relógio de todo o branch: só o admin, com auditoria, como a velocidade do laço.
        app.MapPost("/simulation/observer-speed", (HttpContext http, IConfiguration config, AdminAuditStore audit, SetObserverSpeedRequest request,
            SimulationHost host, WorldHost worldHost) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var time = worldHost.Current.Players.Time;
            if (request.Speed is { } speed && speed != SimulationHost.SkipRung && !time.SpeedList.Contains(speed) && !IsLongRung(worldHost.Current, speed))
                return Results.BadRequest($"speed: um de {string.Join(", ", time.SpeedList)}, {Rungs(worldHost.Current)} ou nulo");
            host.SetObserverSpeed(request.Speed);
            audit.Append(BranchId.Root, worldHost.Current.CurrentDate.TotalHours, access.Actor, "world.observer-speed", "world",
                $"speed={request.Speed?.ToString() ?? "auto"}");
            return Results.Ok(new { speed = request.Speed });
        });

        app.MapGet("/simulation/status", (HttpContext http, IConfiguration config, SimulationHost host, WorldHost worldHost, LivingWorld.Simulation.Players.PlayerService players, TickLoopService loop,
            LivingWorld.Api.Advance.AdvanceService advance) =>
        {
            if (host.IsPaused && AdminEndpoints.Authorize(http, config) is not null) host.SignalPause(); // #1033: o cliente que tem o relógio segue lá
            // #256: o ritmo é o que o motor adotaria AGORA (quem possui, troca ou entra muda o ritmo antes do próximo ciclo do laço): o
            // cliente relê o status logo depois de possuir e não extrapola o relógio na velocidade do ritmo velho.
            var world = worldHost.Current;
            var plan = host.Plan(world, players);
            double? achieved = loop.AchievedHoursPerSecond is > 0 and var measured ? measured : null;
            // #1466: num ritmo longo o cliente prevê o relógio pelo que o laço consegue; antes da primeira medida, pelo ritmo do pulo
            double loopTicks = plan.Long ? Math.Min(plan.TicksPerSecond, (achieved ?? host.SkipHoursPerSecond(world)) * WorldMillis.PerHour / plan.DeltaMs) : plan.TicksPerSecond;
            return Results.Ok(new SimulationStatusResponse(
                host.IsPaused || host.AwaitsEntry,
                host.TicksPerSecond,
                world.CurrentDate.TotalMilliseconds,
                world.CurrentDate.Year,
                plan.DeltaMs,
                host.IsPaused ? host.AdminPause?.Actor : null,
                host.IsPaused ? host.AdminPause?.Reason : null,
                host.IsPaused ? host.AdminPause?.PausedAtTick : null,
                host.IsPaused ? host.AdminPause?.MaxTicks : null,
                plan.Mode.ToString(),
                loopTicks,
                world.Players.Time.TimeScale,
                LivingWorld.Simulation.Players.PlayerService.PlayersPresent(world),
                host.Accelerated,
                host.EffectiveSpeed(world),
                world.Players.Time.SpeedList,
                host.Rung(world, players),
                host.SkipHoursPerSecond(world),
                host.WorldScale(world, players),
                InCollision(world) ? true : null,
                [.. world.Players.Time.LongPacesOn(world.Calendar).Select(p => new LongPaceView(p.Rung, p.Label, p.HoursPerSecond))],
                achieved, advance.Phase is "none" ? null : advance.Phase,
                host.AwaitsEntry && !host.IsPaused ? true : null));
        });
    }

    private static bool IsLongRung(WorldState world, int rung) => world.Players.Time.LongPacesOn(world.Calendar).Any(p => p.Rung == rung);

    private static string Rungs(WorldState world) => string.Join(", ",
        world.Players.Time.LongPacesOn(world.Calendar).Select(p => $"{p.Rung} ({p.Label})").Prepend($"{SimulationHost.SkipRung} (pular)"));

    /// <summary>#912: este mundo colide com outro agora? O cliente só pergunta pela incursão quando o status, que ele já lê, diz que há uma. Lê por índice: o laço pode acrescentar
    /// uma enquanto isto corre.</summary>
    private static bool InCollision(WorldState world)
    {
        if (world.Multiverse?.Incursions is not { } all) return false;
        for (int i = 0; i < all.Count; i++)
            if (!all[i].Over) return true;
        return false;
    }
}
