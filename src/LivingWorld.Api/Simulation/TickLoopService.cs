using LivingWorld.Api.Realtime;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Simulation;

/// <summary>Decide QUANDO chamar <see cref="WorldClock.Tick"/> — nunca
/// O QUE o tick faz (essa fronteira é de <c>rules/simulation-determinism.md</c>: o loop só
/// dirige o relógio, todo o comportamento de simulação continua em <see cref="WorldClock"/> e
/// nos <c>ISimulationSystem</c>). Roda no ritmo de <see cref="SimulationHost.TicksPerSecond"/>
/// enquanto não pausado, e publica o <see cref="ScopeTickDelta"/> de cada escopo com assinante
/// ativo (nunca de todo escopo existente no mundo — ver <see cref="RealtimeGateway.SubscribedScopeKeys"/>).
/// <see cref="RunOneCycle"/> fica público para os testes acionarem um ciclo deterministicamente,
/// sem depender do agendamento de tempo real.</summary>
public sealed class TickLoopService(
    WorldHost worldHost,
    SimulationHost simulationHost,
    RealtimeGateway gateway,
    SavedWorldLibrary library,
    BufferingWorldEventSink sink,
    LivingWorld.Api.Visual.Observable.PresentationNameResolver names,
    LivingWorld.Simulation.Players.PlayerService players,
    LivingWorld.Api.Players.PlayerCommandGateway playerGateway,
    ILogger<TickLoopService>? log = null) : IHostedService
{
    private readonly Dictionary<string, LivingScopeState> _lastStates = new();
    private ScopeProjectionFrame? _lastFrame; // AD-172: o NPC que não mudou reaproveita o registro do tick anterior
    private readonly Dictionary<string, IReadOnlyList<InteriorOccupant>> _lastInteriors = new();
    private readonly Dictionary<string, string> _lastLights = new(); // #258: as luzes ligadas de cada casa assinada (chave = índices), para só publicar quando mudam
    private readonly Dictionary<string, string> _lastInUse = new(); // #306: as peças em uso de cada casa assinada, para só publicar quando mudam
    private const double MaxPausedStepMs = 60_000; // #1033: a máquina que dormiu com o jogo pausado não vence o prazo ao acordar, antes de o cliente dar sinal (num laço de menos de 2 voltas por minuto, o limite é o de duas voltas: o prazo não estica)
    private long? _pausedSeen;
    private CancellationTokenSource? _cts;
    private long _cycles;
    private Task? _loopTask;

    /// <summary>#1033: o relógio real que conta a pausa (um manual nos testes).</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = new CancellationTokenSource();
        library.SaveFailed = Refused;
        _loopTask = RunLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _cts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { }
        }
        library.SaveFailed = null;
    }

    /// <summary>#248: o ritmo é por PRAZO (<see cref="LoopPacer"/>), não "ciclo + espera": a espera de 1/tps depois de um ciclo que demora c ms
    /// dava um período de 1/tps + c e o mundo andava mais devagar que o relógio real (o cliente, que prevê em tempo real, passava à frente
    /// do corpo e era puxado de volta).</summary>
    private async Task RunLoopAsync(CancellationToken token)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var pacer = new LoopPacer();
        while (!token.IsCancellationRequested)
        {
            RunOneCycle();

            // AD-197c: a velocidade do laço é a do ritmo em vigor (tempo real: 20 ticks por segundo; rápido: a do admin)
            double tps = simulationHost.IsPaused ? simulationHost.TicksPerSecond : simulationHost.LastPlan.TicksPerSecond;
            double delayMs = pacer.DelayMs(clock.Elapsed.TotalMilliseconds, tps);
            try
            {
                if (delayMs > 0) await Task.Delay(TimeSpan.FromMilliseconds(delayMs), token);
                else await Task.Yield(); // atrasado: o próximo ciclo já, sem prender a thread
            }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>Um ciclo do loop: avança exatamente um tick se não pausado, depois publica delta
    /// nos escopos com assinante. Não paga custo nenhum de projeção/publish se pausado ou se
    /// ninguém está ouvindo nenhum escopo.</summary>
    public void RunOneCycle()
    {
        lock (library.Gate) RunLockedCycle();
    }

    private void RunLockedCycle()
    {
        Saving(() =>
        {
            library.FinishDailySave(); // #156: o save diário já codificado entra no banco aqui, também com o mundo em pausa
            library.SaveRefused(worldHost.Current);
        });
        if (simulationHost.IsPaused)
        {
            long seen = Clock.GetTimestamp();
            simulationHost.CountPausedTime(_pausedSeen is { } last ? Math.Min(Clock.GetElapsedTime(last, seen).TotalMilliseconds, Math.Max(MaxPausedStepMs, 2000 / simulationHost.TicksPerSecond)) : 0);
            _pausedSeen = seen;
            return;
        }
        _pausedSeen = null;

        // #271: sessão morta (sem canal nem sinal pelo prazo do cenário) solta o corpo; o comando entra no registro como os demais
        playerGateway.ReleaseDeadSessions();

        // #690: alguém atravessa ou vive outro universo sob demanda: o mundo aberto espera, com a pausa e a velocidade como estavam
        if (library.Waits?.Invoke() == true) return;

        // #240: popup aberto de quem joga sozinho: o mundo espera (sem tick, sem projeção); a pausa do admin acima tem precedência
        if (playerGateway.PopupHolding) return;

        // #260: a pausa do jogador (velocidade 0, ele sozinho no mundo): sem tick; os comandos seguem aceitos para ele voltar a 1×
        if (simulationHost.PlayerPaused(worldHost.Current)) return;

        var world = worldHost.Current;
        // AD-197c: o ritmo do mundo escolhe o Δ (fino com jogador, uma hora sem ninguém ou acelerado); o fim do pulo de tempo e a troca
        // de Δ vão para o registro do jogador e para o disco, como os comandos. O save diário só na virada da hora 0
        int recorded = players.Log.Count;
        var plan = library.DuringLoop(() => simulationHost.Cycle(players, () => playerGateway.Log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs)));
        foreach (var record in players.Log.Since(recorded)) playerGateway.Log.Append(record);
        // no tempo real (20 ticks por segundo) a projeção sai no máximo ~5 vezes por segundo real e sempre na hora cheia
        long every = Math.Max(1, (long)Math.Round(plan.TicksPerSecond / 5));
        if (world.CurrentDate.MillisecondOfHour == 0 || ++_cycles % every == 0)
            PublishDeltas(world);
        if (world.CurrentDate.MillisecondOfHour == 0 && world.CurrentDate.TotalHours % 24 == 0)
            Saving(() => library.SaveDaily(world));
    }

    /// <summary>Um save que o banco recusou não derruba o laço (o mundo pararia para sempre, calado): fica no log, e <see cref="SavedWorldLibrary.SaveRefused"/> tenta de novo.</summary>
    private void Saving(Action save)
    {
        try { save(); }
        catch (Exception e) { Refused(e); }
    }

    private void Refused(Exception e) => log?.LogError(e, "O save do mundo foi recusado; ele se grava de novo em instantes");

    /// <summary>Publica o delta dos escopos com assinante para o estado atual do mundo. Público para que
    /// <c>step</c> e <c>advance-year</c> (que avançam o relógio fora do laço) também avisem os clientes.</summary>
    public void PublishDeltas() => PublishDeltas(worldHost.Current);

    private void PublishDeltas(WorldState world)
    {
        long tick = world.CurrentDate.TotalHours;
        playerGateway.Ghosts.Tell(world, names); // #783: só a quem percebe; sem assombração não lê nada

        var subscribed = gateway.SubscribedScopeKeys;
        if (subscribed.Count == 0) // sem assinante, nenhuma projeção (AD-170: custo por NPC-tick igual)
        {
            _lastInteriors.Clear();
            _lastLights.Clear();
            _lastStates.Clear();
            _lastFrame = null;
            return;
        }
        // AD-172: uma leitura do tick para todos os escopos (limites, quem está onde, índices do observável).
        ScopeProjectionFrame? frame = null;
        foreach (var scopeKey in subscribed)
        {
            if (scopeKey.StartsWith("interior:", StringComparison.Ordinal))
            {
                PublishInterior(world, scopeKey, tick);
                continue;
            }

            if (scopeKey != "world" && !scopeKey.StartsWith("city:", StringComparison.Ordinal))
                continue;

            var scope = ParseScope(scopeKey);
            frame ??= new ScopeProjectionFrame(world, names.For(world), _lastFrame);
            var state = LivingScopeProjector.Build(frame, scope, sink.EventsAt(tick));
            var before = _lastStates.TryGetValue(scopeKey, out var previous)
                ? previous
                : LivingScopeState.Empty;

            var delta = ScopeDeltaBuilder.Diff(tick, before, state);
            _lastStates[scopeKey] = state;
            gateway.Publish(scope, delta);
        }

        if (frame is not null) _lastFrame = frame;
        if (_lastInteriors.Count > 0)
            foreach (var gone in _lastInteriors.Keys.Where(key => !subscribed.Contains(key)).ToList())
            {
                _lastInteriors.Remove(gone); // sem assinante, o próximo a assinar começa de uma base nova
                _lastLights.Remove(gone);
                _lastInUse.Remove(gone);
            }
        if (_lastStates.Count > 0)
            foreach (var gone in _lastStates.Keys.Where(key => !subscribed.Contains(key)).ToList())
                _lastStates.Remove(gone); // AD-172: idem para Cidade e Mundo (a base velha daria avanço de processo errado)
    }

    /// <summary>Delta de interior: diferença das ocupações entre dois ticks, publicada só quando mudou.</summary>
    private void PublishInterior(WorldState world, string scopeKey, long tick)
    {
        if (!long.TryParse(scopeKey["interior:".Length..], out long id)) return;
        var built = InteriorProjector.BuildOccupants(world, new BuildingId(id));
        if (built is null) return;

        var before = _lastInteriors.TryGetValue(scopeKey, out var previous) ? previous : [];
        _lastInteriors[scopeKey] = built;
        var diff = InteriorOccupancyDiffer.Diff(before, built);
        var lit = InteriorProjector.LitPieces(world, new BuildingId(id));
        string litKey = string.Join(',', lit);
        bool litChanged = litKey != (_lastLights.TryGetValue(scopeKey, out var lastLit) ? lastLit : "");
        _lastLights[scopeKey] = litKey;
        var inUse = InteriorProjector.InUsePieces(world, new BuildingId(id));
        string useKey = string.Join(',', inUse.Select(u => $"{u.Piece}:{u.Use}"));
        bool useChanged = useKey != (_lastInUse.TryGetValue(scopeKey, out var lastUse) ? lastUse : "");
        _lastInUse[scopeKey] = useKey;
        var delta = new InteriorTickDelta(tick, new BuildingId(id), diff.Entered, diff.Moved, diff.ChangedFloor, diff.Exited, litChanged ? lit : null, useChanged ? inUse : null);
        if (!delta.IsEmpty)
            gateway.Publish(new VisualScope(VisualScopeKind.Interior, id.ToString()), delta);
    }

    private static VisualScope ParseScope(string scopeKey) =>
        scopeKey == "world"
            ? new VisualScope(VisualScopeKind.World, "")
            : new VisualScope(VisualScopeKind.City, scopeKey["city:".Length..]);

}
