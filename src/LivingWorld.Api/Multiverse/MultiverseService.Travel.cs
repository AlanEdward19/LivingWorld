using LivingWorld.Api.World;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: voltar no tempo, entrar em outro universo e viver sob demanda o tempo que ele ficou parado.
public sealed partial class MultiverseService
{
    /// <summary>Quantas vezes se remonta uma linha se a mãe mexeu no instante enquanto ela era montada.</summary>
    private const int ForkTries = 3;
    private MultiverseJobView? _job;
    private string? _jobPlayer;
    private volatile bool _cancel, _calledAway;
    private volatile string? _leaving; // o jogador que o hospedeiro está levando agora
    private Guid _cancelled, _chain; // o andamento cancelado; o que segue em rodadas (a travessia longa de um poder), enquanto segue

    public MultiverseJobView? Job(Guid id) => _job is { } job && job.JobId == id ? job : _slice is { } slice && slice.JobId == id ? slice : null;

    /// <summary>O andamento da travessia ou simulação mais recente: quem abriu a passagem por poder, dentro do mundo, não recebeu id nenhum.</summary>
    public MultiverseJobView? CurrentJob => !Busy && !_slicing.IsCompleted ? _slice : _job;

    /// <summary>A última simulação sob demanda terminou (os testes esperam por ela; o cliente consulta o andamento).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Para a simulação sob demanda na próxima virada de dia. O que já foi vivido fica gravado e ninguém entra; o que a passagem
    /// custou não volta. <paramref name="player"/>: só quem a pediu (nulo: o admin).</summary>
    public Outcome<MultiverseJobView> Cancel(Guid jobId, string? player)
    {
        lock (_library.Gate)
        {
            if (_slice is { Done: false } slice && slice.JobId == jobId) // o mundo é de quem o joga: quem espera por ela a para
            {
                _sliceStop = true;
                return slice;
            }
            if (Job(jobId) is not { } job) return Outcome<MultiverseJobView>.Refuse(404, "jobId: simulação desconhecida");
            if (player is not null && player != _jobPlayer) return Outcome<MultiverseJobView>.Refuse(403, "Só quem pediu a simulação a cancela.");
            if (job.Done && _chain != jobId) return Outcome<MultiverseJobView>.Refuse(409, "A simulação já terminou.");
            (_cancel, _cancelled) = (true, jobId);
            return job;
        }
    }

    /// <summary>Volta ao último instante gravado até <paramref name="toMs"/>: abre uma linha nova ali, sem tocar a mãe, e (com
    /// <paramref name="enter"/>) vai para ela. Com <paramref name="voyager"/>, a pessoa atravessa em corpo: paga, rola e parte daqui.
    /// Depois de agora não há o que ramificar: é viver o tempo que falta.</summary>
    public Outcome<JumpResponse> Jump(long toMs, bool enter, string? name, string source, Voyager? voyager = null) =>
        Jump(toMs, enter, name, source, voyager, rewrite: null);

    private Outcome<JumpResponse> Jump(long toMs, bool enter, string? name, string source, Voyager? voyager, FactRewrite? rewrite)
    {
        Quiet();
        lock (_doors)
        {
            using var hold = Hold(waits: enter || voyager is not null);
            MultiverseRegistry registry;
            WorldState world;
            Guid here;
            CrossingAttempt attempt;
            long? traveler = null;
            lock (_library.Gate)
            {
                if (Registry() is not { } open) return Outcome<JumpResponse>.Refuse(409, OffError);
                if (Busy || Slicing) return Outcome<JumpResponse>.Refuse(409, BusyError);
                (registry, world, here) = (open, _host.Current, _library.CurrentId);
                if (registry.Find(here) is { } mine && !Stands(registry, mine)) return Outcome<JumpResponse>.Refuse(409, EndedError); // #691
                if (toMs > world.CurrentDate.TotalMilliseconds)
                    return voyager is null ? Forward(registry, toMs) : Outcome<JumpResponse>.Refuse(409, "toMs: para a frente não se salta, se vive");
                Npc? npc = null;
                if (voyager is not null && Unfit(world, voyager, out npc, out int status) is { } unfit) return Outcome<JumpResponse>.Refuse(status, unfit);
                if (toMs < world.CurrentDate.TotalMilliseconds && !_library.Instants(here).Any(i => i.Tick * WorldMillis.PerHour <= toMs))
                    return Outcome<JumpResponse>.Refuse(404, "toMs: não há instante gravado tão antigo nesta linha");
                if (Full(registry, world.Multiverse!.Rules) is { } full)
                    return Outcome<JumpResponse>.Refuse(409, full);
                attempt = new CrossingAttempt(ResolutionResult.Success, toMs, 0);
                if (npc is not null && Prepare(world, npc, voyager!, toMs, null, name) is { } prepared)
                    return prepared.Ok ? new JumpResponse(null, world.CurrentDate.TotalMilliseconds, null, prepared.Value!.Outcome, prepared.Value.Detail, npc.Id.Value)
                        : Outcome<JumpResponse>.Refuse(prepared.Status, prepared.Error);
                if (npc is not null)
                {
                    var tried = Try(world, npc, voyager!, toMs);
                    if (!tried.Ok) return Outcome<JumpResponse>.Refuse(tried.Status, tried.Error);
                    attempt = tried.Value!.Attempt;
                    traveler = npc.Id.Value;
                    if (!attempt.Opened) return new JumpResponse(null, world.CurrentDate.TotalMilliseconds, null, Label(attempt.Result), Detail(attempt), traveler);
                }
            }
            var opened = OpenBranch(registry, here, world, () => _library.Save(world), attempt.ToMs!.Value, name, source, rewrite: rewrite);
            if (!opened.Ok) return Outcome<JumpResponse>.Refuse(opened.Status, opened.Error);
            var (id, child, at) = opened.Value!;
            NpcId? body;
            var lost = new List<LeftBehind>();
            try { body = enter || voyager is not null ? Arrive(registry, world, id, child, voyager, lost) : null; }
            catch (WorldBusyException e) // quem ia não foi, e quem o chamou devolve o que custou: a linha que só se abriu para isso não fica guardada à toa
            {
                Unopen(registry, id);
                return Outcome<JumpResponse>.Refuse(409, e.Message);
            }
            lock (_library.Gate) return new JumpResponse(View(registry, registry.Find(id)!), at, null, Label(attempt.Result), Detail(Detail(attempt), lost), body?.Value);
        }
    }

    /// <summary>Desfaz a linha que este pedido abriu e em que ninguém chegou. Se algo já a segura (alguém a caminho, uma marca), ela fica.</summary>
    private void Unopen(MultiverseRegistry registry, Guid line)
    {
        lock (_library.Gate)
        {
            if (HeldBy(line) is not null || !_library.DropLine(line)) return;
            if (registry.Find(line) is { } gone) Collapsed(registry, gone);
            Persist(registry);
        }
    }

    private sealed record Branch(Guid Id, WorldState World, long AtMs);

    /// <summary>Abre a linha a partir do último instante que <paramref name="here"/> tem gravado até <paramref name="toMs"/> e a registra, sem ir para
    /// ela. Lê e grava com o portão preso; montar, que é o que demora, fica fora dele.</summary>
    private Outcome<Branch> OpenBranch(MultiverseRegistry registry, Guid here, WorldState world, Action save, long toMs, string? name, string source, bool numbered = true,
        FactRewrite? rewrite = null, bool ready = false)
    {
        try
        {
            for (int tries = 0; tries < ForkTries; tries++)
            {
                SavedWorldLibrary.ForkPlan? plan;
                lock (_library.Gate)
                {
                    if (tries == 0 && toMs >= world.CurrentDate.TotalMilliseconds) save(); // agora também é um instante a que se volta
                    var instants = _library.Instants(here);
                    if (instants.Count == 0) return Outcome<Branch>.Refuse(404, "não há instante gravado nesta linha");
                    var from = instants.LastOrDefault(i => i.Tick * WorldMillis.PerHour <= toMs, instants[0]);
                    long number = registry.TakeForkNumber();
                    Persist(registry); // o número está gasto antes de a linha existir: nem uma queda aqui o repete
                    plan = _library.PlanFork(from.Owner, from.Tick, checked((int)number), numbered ? $"{source}-{number}" : source,
                        UniqueName(string.IsNullOrWhiteSpace(name) ? LineNames.Of(OriginOf(registry, from.Owner).Name, number) : name.Trim()));
                }
                if (plan is null) continue;
                var built = plan.Build();
                lock (_library.Gate)
                {
                    if (_library.Info(WorldIdentity.WorldIdFor(built.World.Seed)) is not null) return Outcome<Branch>.Refuse(409, "Esta linha já existe.");
                    if (_library.AddFork(built) is not { } info) continue;
                    long at = built.World.CurrentDate.TotalMilliseconds;
                    registry.Add(info.WorldId, plan.Owner, UniverseKind.Branch, info.Name, built.World.Seed, built.World.OriginSeed(), at, at);
                    registry.Describe(info.WorldId, built.World);
                    if (rewrite is not null)
                    {
                        registry.Rewrote(info.WorldId, rewrite);
                        registry.Pin(info.WorldId, true); // marco do console: a coleta não a leva, só a ordem de apagar
                    }
                    registry.Append("branched", [plan.Owner, info.WorldId], info.Name, [at, at]);
                    Persist(registry);
                    if (ready) Ready(new Near(info.WorldId, built.World, new BufferingWorldEventSink()));
                    return new Branch(info.WorldId, built.World, at);
                }
            }
            return Outcome<Branch>.Refuse(409, "O instante pedido mudou enquanto a passagem se abria. Tente de novo.");
        }
        catch (InvalidDataException e) { return Outcome<Branch>.Refuse(409, e.Message); }
    }

    /// <summary>O universo de que <paramref name="id"/> descende, por quantas linhas forem.</summary>
    private static UniverseRecord OriginOf(MultiverseRegistry registry, Guid id)
    {
        var record = registry.Find(id)!;
        while (record.ParentId is { } parent && registry.Find(parent) is { } mother) record = mother;
        return record;
    }

    /// <summary>Entra em <paramref name="id"/>. Se ele ficou parado, vive antes o que faltou (até o orçamento do cenário por pedido),
    /// em segundo plano; o universo de partida espera. <paramref name="voyager"/> paga e rola antes (só quando dá para chegar
    /// neste pedido) e parte no fim, quando há onde chegar.</summary>
    public Outcome<MultiverseJobView> Enter(Guid id, Voyager? voyager = null) => Enter(id, voyager, Guid.NewGuid());

    private Outcome<MultiverseJobView> Enter(Guid id, Voyager? voyager, Guid jobId)
    {
        Quiet();
        lock (_doors)
        {
            using var hold = Hold(waits: true);
            MultiverseRegistry registry;
            WorldState origin;
            SnapshotBlocks blocks;
            lock (_library.Gate)
            {
                if (Registry() is not { } open) return Outcome<MultiverseJobView>.Refuse(409, OffError);
                if (Busy || Slicing) return Outcome<MultiverseJobView>.Refuse(409, BusyError);
                if (open.Find(id) is not { } target) return Outcome<MultiverseJobView>.Refuse(404, "universo desconhecido");
                if (!Stands(open, target)) return Outcome<MultiverseJobView>.Refuse(409, EndedError); // #691
                if (id == _library.CurrentId) return Outcome<MultiverseJobView>.Refuse(409, "este já é o universo aberto");
                (registry, origin) = (open, _host.Current);
                Npc? npc = null;
                if (voyager is not null && Unfit(origin, voyager, out npc, out int status) is { } unfit) return Outcome<MultiverseJobView>.Refuse(status, unfit);
                if (npc is not null && HeldAtRift(open, origin, npc, voyager!, id)) return Outcome<MultiverseJobView>.Refuse(409, HeldAtRiftError);
                if (npc is not null && !ByRift(open, origin, npc, voyager!, id) && Prepare(origin, npc, voyager!, null, open.Find(id)!.Seed, null) is { } prepared)
                {
                    long at = origin.CurrentDate.TotalMilliseconds; // não vira o andamento atual: nada corre ainda
                    return prepared.Ok ? new MultiverseJobView(jobId, id, prepared.Value!.Outcome == Preparing ? Preparing : "refused", at, at, at, 0, true, false, false, false, "", npc.Id.Value, prepared.Value.Outcome, prepared.Value.Detail)
                        : Outcome<MultiverseJobView>.Refuse(prepared.Status, prepared.Error);
                }
                if (_library.ReadBlocks(id) is not { } read) return Outcome<MultiverseJobView>.Refuse(409, "este universo não tem instante gravado");
                blocks = read;
                _library.KeepOpen(id);
            }
            bool living = false;
            var lost = new List<LeftBehind>();
            try
            {
                var restored = RestoredWorld.Of(blocks);
                var world = restored.World;
                var sink = new BufferingWorldEventSink();
                MultiverseJobView job;
                lock (_library.Gate)
                {
                    _library.AdoptDormant(id, restored);
                    if (Recover(registry, world, ContextOf(world, sink))) _library.SaveDormant(id, world, sink);
                    long from = world.CurrentDate.TotalMilliseconds;
                    long now = registry.NowMs(registry.Find(id)!) / WorldMillis.PerHour * WorldMillis.PerHour; // a dívida se paga em horas cheias
                    long to = Math.Min(now, from + world.Multiverse!.Rules.CatchUpMaxDays * DayMs(world));
                    job = new MultiverseJobView(jobId, id, "simulating", from, from, Math.Max(from, to), 0, false, false, to < now, false, "", voyager?.Npc.Value);
                    if (voyager is not null && !job.Partial)
                    {
                        if (Unfit(origin, voyager, out var body, out int status) is { } unfit) return Outcome<MultiverseJobView>.Refuse(status, unfit);
                        if (HeldAtRift(registry, origin, body!, voyager, id)) return Outcome<MultiverseJobView>.Refuse(409, HeldAtRiftError);
                        var tried = ByRift(registry, origin, body!, voyager, id) ? new Rolled(new CrossingAttempt(ResolutionResult.Success, null, 0)) : Try(origin, body!, voyager, null);
                        if (!tried.Ok) return Outcome<MultiverseJobView>.Refuse(tried.Status, tried.Error);
                        var attempt = tried.Value!.Attempt;
                        job = job with { Outcome = Label(attempt.Result), Detail = Detail(attempt) };
                        if (!attempt.Opened) return _job = job with { Stage = "refused", Done = true, ToMs = from, Progress = 1 };
                    }
                    if (to > from)
                    {
                        living = true;
                        Start(job, world, sink, voyager, () => Arrive(registry, origin, id, world, voyager, lost), lost);
                        return job;
                    }
                }
                var here = Arrive(registry, origin, id, world, voyager, lost);
                return _job = job with { Stage = "arrived", Progress = 1, Done = true, Entered = true, NpcId = here?.Value, Detail = Detail(job.Detail, lost) };
            }
            catch (Exception e) when (e is InvalidDataException or WorldBusyException)
            {
                return Outcome<MultiverseJobView>.Refuse(409, e.Message);
            }
            finally { if (!living) _library.KeepOpen(null); }
        }
    }

    private bool Busy => _job is { Done: false };

    /// <summary>Avançar é viver (ADR-0068): o próprio universo aberto anda até <paramref name="toMs"/>, com o mesmo orçamento.</summary>
    private Outcome<JumpResponse> Forward(MultiverseRegistry registry, long toMs)
    {
        var world = _host.Current;
        long from = world.CurrentDate.TotalMilliseconds;
        long to = Math.Min(toMs, from + world.Multiverse!.Rules.CatchUpMaxDays * DayMs(world));
        var job = new MultiverseJobView(Guid.NewGuid(), registry.ActiveId, "simulating", from, from, to, 0, false, false, to < toMs, false, "");
        Start(job, world, null, null, null, []);
        return new JumpResponse(View(registry, registry.Find(registry.ActiveId)!), from, job);
    }

    /// <summary>A linha parada que se passa a viver, para os testes: ninguém a segura depois.</summary>
    public Action<WorldState>? Visiting { get; set; }

    /// <summary>Enquanto a simulação corre, o mundo aberto espera (<see cref="SavedWorldLibrary.Waits"/>) e não pode ser trocado
    /// (<see cref="SavedWorldLibrary.Moving"/>); a pausa e a velocidade de quem joga não são tocadas.</summary>
    private void Start(MultiverseJobView job, WorldState world, BufferingWorldEventSink? sink, Voyager? voyager, Func<NpcId?>? arrive, List<LeftBehind> lost)
    {
        (_job, _jobPlayer, _cancel) = (job, voyager?.PlayerId, _cancelled == job.JobId);
        if (sink is not null) Visiting?.Invoke(world);
        Running = Task.Factory.StartNew(() => // #870: numa thread só dela, que leva consigo a memória por thread que o motor guarda do mundo que viveu
        {
            try
            {
                bool whole = Live(job, world, sink);
                bool stopped = !whole || _cancel;
                bool enter = !stopped && !job.Partial && arrive is not null;
                var body = enter ? arrive!() : null;
                lock (_library.Gate)
                    _job = _job! with
                    {
                        Stage = enter ? "arrived" : stopped ? "cancelled" : "done",
                        Progress = whole ? 1 : _job.Progress,
                        AtMs = world.CurrentDate.TotalMilliseconds,
                        Done = true,
                        Entered = enter,
                        Partial = job.Partial || stopped,
                        NpcId = body?.Value ?? _job.NpcId,
                        Detail = Detail(_job.Detail, lost),
                    };
            }
            catch (WorldBusyException e) // não foi, e há o que dizer a quem ia: não é defeito
            {
                lock (_library.Gate) _job = _job! with { Stage = "refused", Done = true, Failed = true, Error = e.Message };
            }
            catch (Exception e)
            {
                lock (_library.Gate) _job = _job! with { Stage = "failed", Done = true, Failed = true, Error = e.Message };
            }
            finally { if (sink is not null) _library.KeepOpen(null); } // só o parado tem arquivo preso; o do aberto não é daqui, e pode ser o de uma fatia
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Vive <paramref name="world"/> hora a hora até o alvo; falso se parou antes (cancelado). O aberto (sem
    /// <paramref name="sink"/>) anda com o relógio dele; o parado anda à parte, com relógio próprio, fora do portão. Em qualquer dos dois a virada
    /// do dia atende as travessias, e a do mês grava. Determinística: parar no meio e continuar depois dá o mesmo mundo.</summary>
    /// <paramref name="aside"/>: é uma fatia da #691, vivida ao lado do mundo aberto.
    private bool Live(MultiverseJobView job, WorldState world, BufferingWorldEventSink? sink, bool aside = false, bool stopping = true)
    {
        var clock = sink is null ? _host.Clock : new WorldClock(ScenarioRunner.DefaultSystems(conversationSessions: new ConversationSessionStore(),
            chronicles: new ChronicleGenerationSystem(), extraordinary: world.Extraordinary), sink: sink)
        {
            DayTurned = w => DayTurnedDormant(job.UniverseId, w, sink),
            HourTurned = w => HourTurnedDormant(job.UniverseId, w, sink),
        };
        bool whole = true; // quem parou no meio de uma hora (alguém jogava lá) a completa no primeiro passo: o tick não passa da hora cheia
        while (world.CurrentDate.TotalMilliseconds < job.ToMs)
        {
            Step(WorldMillis.PerHour);
            long tick = world.CurrentDate.TotalHours;
            if (sink is null && _calledAway && world.CurrentDate.TotalMilliseconds < job.ToMs) // quem joga acabou de passar por uma passagem
            {
                whole = false;
                break;
            }
            if (!InstantGrid.IsDayTurn(world.Calendar, tick)) continue;
            long at = world.CurrentDate.TotalMilliseconds;
            double progress = Math.Round((double)(at - job.FromMs) / Math.Max(1, job.ToMs - job.FromMs), 4);
            if (aside) _slice = job with { AtMs = at, Progress = progress };
            else _job = _job! with { AtMs = at, Progress = progress };
            if (at < job.ToMs && (aside ? _sliceStop && stopping : _cancel))
            {
                whole = false;
                break;
            }
            if (InstantGrid.IsMonthTurn(world.Calendar, tick)) Keep();
        }
        Keep();
        return whole;

        void Step(int ms)
        {
            if (sink is not null)
            {
                clock.Tick(world, ms);
                if (!aside) return;
                if (Interlocked.Increment(ref _sliceLived) == 1) Interlocked.Exchange(ref _livingBegan, Time.GetTimestamp());
                HourAside?.Invoke();
                return;
            }
            if (LastHour(world)) Quiet(); // #691: a virada do dia espera a fatia, como no laço
            lock (_library.Gate)
            {
                SameWorld(world);
                clock.Tick(world, ms);
            }
        }

        void Keep()
        {
            if (sink is null)
            {
                lock (_library.Gate)
                {
                    SameWorld(world);
                    _library.Save(world);
                }
                return;
            }
            SaveDormant(job.UniverseId, world, sink);
        }
    }

    private void SaveDormant(Guid id, WorldState world, BufferingWorldEventSink sink)
    {
        _library.SaveDormant(id, world, sink);
        lock (_library.Gate)
        {
            if (_store.Of(id) is not { } registry) return;
            registry.Simulated(id, world.CurrentDate.TotalMilliseconds);
            if (world.Multiverse is { } state) registry.Incursions?.Saved(id, state, world.CurrentDate.TotalMilliseconds, DayMs(world));
            Persist(registry);
        }
    }

    private void SameWorld(WorldState expected)
    {
        if (!ReferenceEquals(expected, _host.Current)) throw new WorldBusyException("O mundo aberto foi trocado durante a travessia.");
    }
}
