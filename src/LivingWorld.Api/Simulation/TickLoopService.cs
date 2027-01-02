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
    ILogger<TickLoopService>? log = null,
    LongRunOptions? longRun = null,
    LivingWorld.Api.Advance.AdvanceService? advance = null,
    LivingWorld.Api.Observation.ObservationHeartbeat? watchers = null) : IHostedService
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
    public TimeProvider Clock
    {
        get => _clock;
        set => (_clock, _sliceBegan, _publishedAt, _savedAt, _pausedSeen) = (value, null, null, null, null); // os instantes do relógio velho não dizem nada no novo
    }

    private TimeProvider _clock = TimeProvider.System;

    /// <summary>#1466: como correr num ritmo longo.</summary>
    public LongRunOptions LongRun { get; set; } = longRun ?? new();

    /// <summary>#1466: horas de mundo por segundo real que o laço está conseguindo; 0 parado ou antes da primeira medida.</summary>
    public double AchievedHoursPerSecond => _meter.HoursPerSecond;

    private readonly SpeedMeter _meter = new();
    private RhythmPlan _metered;
    private double _owedTicks; // ticks que o ritmo longo pediu e ainda não rodaram; o que não coube é esquecido, nunca atraso
    private long? _sliceBegan, _publishedAt, _savedAt;
    private long _publishedTick;
    private bool _longBehind; // num ritmo longo, o mundo andou além do que está gravado e do que se mostrou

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
            if (RunLongSlice() is { } rest)
            {
                try { await RestAsync(rest, token); }
                catch (OperationCanceledException) { }
                continue;
            }
            double beganMs = clock.Elapsed.TotalMilliseconds;
            RunOneCycle();
            double cycleMs = clock.Elapsed.TotalMilliseconds - beganMs;

            // AD-197c: a velocidade do laço é a do ritmo em vigor (tempo real: 20 ticks por segundo; rápido: a do admin)
            double tps = simulationHost.IsPaused ? simulationHost.TicksPerSecond : simulationHost.LastPlan.TicksPerSecond;
            double delayMs = pacer.DelayMs(clock.Elapsed.TotalMilliseconds, tps);
            try
            {
                if (delayMs > 0 && delayMs >= cycleMs * LoopPacer.BreathShare) await Task.Delay(TimeSpan.FromMilliseconds(delayMs), token);
                else await RestAsync(LoopPacer.RestMs(delayMs, cycleMs), token); // #1597: atrasado, o próximo ciclo quase já: antes, a vez de quem espera o mundo
            }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>#1466: a espera entre duas fatias. A folga curta é ativa: o relógio do Windows arredonda 1 ms para 15, e cada fatia perderia um terço.</summary>
    private static async Task RestAsync(double ms, CancellationToken token)
    {
        if (ms > 2)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(ms), token);
            return;
        }
        var spin = new SpinWait();
        for (long from = System.Diagnostics.Stopwatch.GetTimestamp(); System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds < ms;) spin.SpinOnce(sleep1Threshold: -1);
        await Task.Yield();
    }

    /// <summary>#1466: uma fatia de um ritmo longo: os mesmos ciclos de um em um, tantos quantos o ritmo pede ou couberem em
    /// <see cref="LongRunOptions.SliceMs"/>, com o mundo preso uma vez só. Devolve quantos ms descansar antes da próxima; nulo se o ritmo não é longo.</summary>
    public double? RunLongSlice()
    {
        lock (library.Gate)
        {
            var plan = simulationHost.IsPaused ? default : simulationHost.Plan(worldHost.Current, players);
            if (!plan.Long)
            {
                _sliceBegan = null;
                _owedTicks = 0;
                return null;
            }
            long began = Clock.GetTimestamp();
            double sinceMs = _sliceBegan is { } last ? Clock.GetElapsedTime(last, began).TotalMilliseconds : 0;
            // a dívida nunca passa do que duas fatias pediriam: a máquina que não acompanha corre mais devagar, não corre atrás
            double most = double.IsPositiveInfinity(plan.TicksPerSecond) ? plan.TicksPerSecond : Math.Max(1, plan.TicksPerSecond * 2 * LongRun.SliceMs / 1000); // infinito vezes uma fatia de 0 não é número, e a dívida nunca mais seria
            _owedTicks = Math.Min(most, _owedTicks + (sinceMs > 0 ? plan.TicksPerSecond * sinceMs / 1000 : 1));
            _sliceBegan = began;
            while (_owedTicks >= 1)
            {
                long before = worldHost.Current.CurrentDate.TotalMilliseconds;
                RunLockedCycle();
                if (worldHost.Current.CurrentDate.TotalMilliseconds == before) return PausedRestMs; // algo segura o mundo (travessia, janela aberta)
                _owedTicks--;
                if (Clock.GetElapsedTime(began).TotalMilliseconds >= LongRun.SliceMs) return LongRun.BreathMs;
                if (simulationHost.IsPaused || !simulationHost.Plan(worldHost.Current, players).Long) return 0;
            }
            return Math.Clamp((1 - _owedTicks) * 1000 / plan.TicksPerSecond, LongRun.BreathMs, PausedRestMs);
        }
    }

    private const double PausedRestMs = 50;

    /// <summary>#1466: o que ficou por mostrar e por gravar quando um ritmo longo acaba ou o mundo é pausado: ninguém fica olhando para um dia que já passou, e
    /// uma queda depois de pausar não perde o que se viu.</summary>
    private void SettleLong(WorldState world)
    {
        if (!_longBehind) return;
        _longBehind = false;
        PublishDeltas(world);
        SaveLong(world);
    }

    /// <summary>O mundo parou, seja pela pausa do admin, por uma janela aberta ou pela velocidade 0 de quem joga (o corpo em perigo).</summary>
    private void Halt(WorldState world)
    {
        SettleLong(world);
        _meter.Reset();
    }

    private bool ShowDue => _publishedAt is not { } shown || Clock.GetElapsedTime(shown).TotalMilliseconds >= 1000 / LongRun.UpdatesPerSecond;

    private void SaveLong(WorldState world)
    {
        _savedAt = Clock.GetTimestamp();
        Saving(() => library.SaveDaily(world));
    }

    /// <summary>#1466: depois de cada tick de um ritmo longo: envio e gravação no tempo real, não no do mundo. Um mundo com linhas do tempo grava também toda
    /// virada de mês, os instantes a que dá para voltar (como o avanço de ano), e todo dia se há
    /// outro universo no registro (<see cref="SavedWorldLibrary.SavesEachDay"/>).</summary>
    private void AfterLongTick(WorldState world)
    {
        _longBehind = true;
        var date = world.CurrentDate;
        bool day = date.MillisecondOfHour == 0 && date.Hour == 0;
        bool save = day && (_savedAt is not { } saved || Clock.GetElapsedTime(saved).TotalSeconds >= LongRun.SaveEverySeconds
            || (world.Multiverse is not null && (date.Day == 0 || library.SavesEachDay?.Invoke() == true)));
        if (save || ShowDue)
            PublishDeltas(world); // também antes de gravar, que leva os eventos embora
        if (!save) return;
        SaveLong(world);
        _longBehind = false;
    }

    /// <summary>#1466: a medida da velocidade conseguida; a troca de ritmo recomeça a conta.</summary>
    private void Meter(WorldState world, RhythmPlan plan)
    {
        if (plan != _metered) _meter.Reset();
        _metered = plan;
        NoteSpeed(world);
    }

    private void NoteSpeed(WorldState world) => _meter.Note(Clock.GetElapsedTime(0, Clock.GetTimestamp()).TotalMilliseconds, world.CurrentDate.TotalMilliseconds);

    /// <summary>Um ciclo do loop: avança exatamente um tick se não pausado, depois publica delta
    /// nos escopos com assinante. Não paga custo nenhum de projeção/publish se pausado ou se
    /// ninguém está ouvindo nenhum escopo.</summary>
    public void RunOneCycle()
    {
        lock (library.Gate) RunLockedCycle();
    }

    private bool _someoneHere;

    /// <summary>ADR-0050 (adendo): o último saiu do mundo (voltou ao menu): num servidor de jogo o relógio espera o próximo. Quem só perdeu o sinal (a máquina
    /// engasgou) não escolheu sair: quando o sinal volta, o tempo volta com ele.</summary>
    private void NoteWhoIsHere()
    {
        if (!simulationHost.WaitsAtMenu) return;
        bool here = watchers?.Anyone == true || LivingWorld.Simulation.Players.PlayerService.PlayersPresent(worldHost.Current) > 0;
        if (here == _someoneHere) return;
        _someoneHere = here;
        if (!here) simulationHost.Empty();
        else if (watchers?.Lapsed == true) simulationHost.Enter();
    }

    private void RunLockedCycle()
    {
        Saving(() =>
        {
            library.FinishDailySave(); // #156: o save diário já codificado entra no banco aqui, também com o mundo em pausa
            library.SaveRefused(worldHost.Current);
        });
        NoteWhoIsHere();
        if (simulationHost.IsPaused)
        {
            Halt(worldHost.Current);
            long seen = Clock.GetTimestamp();
            simulationHost.CountPausedTime(_pausedSeen is { } last ? Math.Min(Clock.GetElapsedTime(last, seen).TotalMilliseconds, Math.Max(MaxPausedStepMs, 2000 / simulationHost.TicksPerSecond)) : 0);
            _pausedSeen = seen;
            return;
        }
        _pausedSeen = null;

        // #271: sessão morta (sem canal nem sinal pelo prazo do cenário) solta o corpo; o comando entra no registro como os demais
        playerGateway.ReleaseDeadSessions();

        // #690: alguém atravessa ou vive outro universo sob demanda: o mundo aberto espera, com a pausa e a velocidade como estavam
        if (library.Waits?.Invoke() == true)
        {
            // #1466: quem olha vê onde o mundo parou; a gravação fica para o fim da travessia, que tem as dela
            if (_longBehind && ShowDue && worldHost.Current.CurrentDate.TotalHours != _publishedTick) PublishDeltas(worldHost.Current);
            NoteSpeed(worldHost.Current);
            return;
        }

        // #1466: o avanço em pausa, ou acabado e com o resumo aberto
        if (advance?.Holds() == true)
        {
            Halt(worldHost.Current);
            return;
        }

        // ADR-0050 (adendo): no menu, tempo nenhum passa
        if (simulationHost.AwaitsEntry)
        {
            Halt(worldHost.Current);
            return;
        }

        // #240: popup aberto de quem joga sozinho: o mundo espera (sem tick, sem projeção); a pausa do admin acima tem precedência
        if (advance?.Running != true && playerGateway.PopupHolding)
        {
            Halt(worldHost.Current);
            return;
        }

        // #260: a pausa do jogador (velocidade 0, ele sozinho no mundo): sem tick; os comandos seguem aceitos para ele voltar a 1×
        if (simulationHost.PlayerPaused(worldHost.Current))
        {
            Halt(worldHost.Current);
            return;
        }

        var world = worldHost.Current;
        // AD-197c: o ritmo do mundo escolhe o Δ (fino com jogador, uma hora sem ninguém ou acelerado); o fim do pulo de tempo e a troca
        // de Δ vão para o registro do jogador e para o disco, como os comandos. O save diário só na virada da hora 0
        int recorded = players.Log.Count;
        var plan = library.DuringLoop(() => simulationHost.Cycle(players, () => playerGateway.Log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs)));
        foreach (var record in players.Log.Since(recorded)) playerGateway.Log.Append(record);
        Meter(world, plan);
        advance?.AfterTick(world); // #1466: antes de gravar e mostrar, para quem volta ao corpo já estar nele
        if (plan.Long)
        {
            AfterLongTick(world);
            return;
        }
        SettleLong(world);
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
        long tick = world.CurrentDate.TotalHours, shown = _publishedTick;
        _publishedTick = tick;
        _publishedAt = Clock.GetTimestamp();
        var events = tick - shown > 1 && _longBehind ? sink.EventsAfter(shown, LongRun.EventsPerUpdate) : null; // #1466: o que passou desde o último envio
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
            var state = LivingScopeProjector.Build(frame, scope, events ?? sink.EventsAt(tick));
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
