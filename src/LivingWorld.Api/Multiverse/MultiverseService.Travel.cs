using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: voltar no tempo, entrar em outro universo e viver sob demanda o tempo que ele ficou parado.
public sealed partial class MultiverseService
{
    /// <summary>De quantos em quantos dias a simulação sob demanda grava o que já viveu.</summary>
    private const int SaveEveryDays = 30;
    private MultiverseJobView? _job;

    public MultiverseJobView? Job(Guid id) => _job is { } job && job.JobId == id ? job : null;

    /// <summary>A última simulação sob demanda terminou (os testes esperam por ela; o cliente consulta o andamento).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Volta ao último instante gravado até <paramref name="toMs"/>: abre uma linha nova ali, sem tocar a mãe, e (com
    /// <paramref name="enter"/>) vai para ela. Com <paramref name="voyager"/>, a pessoa atravessa em corpo: paga, rola e parte daqui.
    /// Depois de agora não há o que ramificar: é viver o tempo que falta.</summary>
    public Outcome<JumpResponse> Jump(long toMs, bool enter, string? name, string source, Voyager? voyager = null)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<JumpResponse>.Refuse(409, OffError);
            if (Busy) return Outcome<JumpResponse>.Refuse(409, "Há uma simulação sob demanda em curso.");
            var world = _host.Current;
            if (toMs > world.CurrentDate.TotalMilliseconds)
                return voyager is null ? Forward(registry, toMs) : Outcome<JumpResponse>.Refuse(409, "toMs: para a frente não se salta, se vive");
            Npc? npc = null;
            if (voyager is not null && Unfit(world, voyager, out npc, out int status) is { } unfit) return Outcome<JumpResponse>.Refuse(status, unfit);
            if (InstantUpTo(world, toMs).Tick < 0) return Outcome<JumpResponse>.Refuse(404, "toMs: não há instante gravado tão antigo nesta linha");
            if (!MakeRoom(registry)) return Outcome<JumpResponse>.Refuse(409, "Multiverse.MaxUniverses: teto cheio e todos ancorados");
            var attempt = new CrossingAttempt(ResolutionResult.Success, toMs, 0);
            if (npc is not null)
            {
                var tried = Try(world, npc, voyager!, toMs);
                if (!tried.Ok) return Outcome<JumpResponse>.Refuse(tried.Status, tried.Error);
                attempt = tried.Value!.Attempt;
                if (!attempt.Opened) return new JumpResponse(null, world.CurrentDate.TotalMilliseconds, null, Label(attempt.Result), Detail(attempt), npc.Id.Value);
            }
            var opened = OpenBranch(registry, world, attempt.ToMs!.Value, name, source);
            if (!opened.Ok) return Outcome<JumpResponse>.Refuse(opened.Status, opened.Error);
            var (id, child, at) = opened.Value!;
            var body = enter || npc is not null ? Arrive(registry, id, child, voyager) : null;
            return new JumpResponse(View(registry, registry.Find(id)!), at, null, Label(attempt.Result), Detail(attempt), body?.Value);
        }
    }

    private sealed record Branch(Guid Id, WorldState World, long AtMs);

    /// <summary>O último instante gravado até <paramref name="toMs"/> e a linha que o guarda; tick negativo = nenhum.</summary>
    private (long Tick, Guid Owner) InstantUpTo(WorldState world, long toMs)
    {
        if (world.CurrentDate.TotalMilliseconds <= toMs) return (world.CurrentDate.TotalHours, _library.CurrentId);
        return _library.Instants(_library.CurrentId).LastOrDefault(i => i.Tick * WorldMillis.PerHour <= toMs, (-1, default));
    }

    /// <summary>Abre a linha a partir do instante gravado e a registra, sem ir para ela.</summary>
    private Outcome<Branch> OpenBranch(MultiverseRegistry registry, WorldState world, long toMs, string? name, string source)
    {
        if (!MakeRoom(registry)) return Outcome<Branch>.Refuse(409, "Multiverse.MaxUniverses: teto cheio e todos ancorados");
        _library.Save(world); // agora também é um instante a que se volta
        var from = _library.Instants(_library.CurrentId).LastOrDefault(i => i.Tick * WorldMillis.PerHour <= toMs, _library.Instants(_library.CurrentId)[0]);
        long number = registry.TakeForkNumber();
        var (info, child) = _library.Fork(from.Owner, from.Tick, $"{source}-{number}",
            UniqueName(string.IsNullOrWhiteSpace(name) ? $"{Short(registry.Find(from.Owner)!.Name)} · linha {number}" : name.Trim()));
        long at = child.CurrentDate.TotalMilliseconds;
        registry.Add(info.WorldId, from.Owner, UniverseKind.Branch, info.Name, child.Seed, child.OriginSeed(), at, at);
        registry.Append("branched", [from.Owner, info.WorldId], info.Name, [at, at]);
        _store.Save(registry);
        return new Branch(info.WorldId, child, at);
    }

    private static string Short(string name) => name.Length <= 20 ? name : name[..20].TrimEnd();

    /// <summary>Entra em <paramref name="id"/>. Se ele ficou parado, vive antes o que faltou (até o orçamento do cenário por pedido),
    /// em segundo plano; o universo de partida espera em pausa. <paramref name="voyager"/> paga e rola antes (só quando dá para chegar
    /// neste pedido) e parte no fim, quando há onde chegar.</summary>
    public Outcome<MultiverseJobView> Enter(Guid id, Voyager? voyager = null)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<MultiverseJobView>.Refuse(409, OffError);
            if (Busy) return Outcome<MultiverseJobView>.Refuse(409, "Há uma simulação sob demanda em curso.");
            if (registry.Find(id) is not { } target) return Outcome<MultiverseJobView>.Refuse(404, "universo desconhecido");
            if (id == _library.CurrentId) return Outcome<MultiverseJobView>.Refuse(409, "este já é o universo aberto");
            Npc? npc = null;
            if (voyager is not null && Unfit(_host.Current, voyager, out npc, out int status) is { } unfit) return Outcome<MultiverseJobView>.Refuse(status, unfit);
            var world = _library.LoadDormant(id);
            Recover(registry, world);
            long from = world.CurrentDate.TotalMilliseconds;
            long now = registry.NowMs(target) / WorldMillis.PerHour * WorldMillis.PerHour; // a dívida se paga em horas cheias
            long to = Math.Min(now, from + world.Multiverse!.Rules.CatchUpMaxDays * DayMs(world));
            var job = new MultiverseJobView(Guid.NewGuid(), id, "simulating", from, from, Math.Max(from, to), 0, false, false, to < now, false, "", npc?.Id.Value);
            if (npc is not null && !job.Partial)
            {
                var tried = Try(_host.Current, npc, voyager!, null);
                if (!tried.Ok) return Outcome<MultiverseJobView>.Refuse(tried.Status, tried.Error);
                var attempt = tried.Value!.Attempt;
                job = job with { Outcome = Label(attempt.Result), Detail = Detail(attempt) };
                if (!attempt.Opened) return _job = job with { Stage = "refused", Done = true, ToMs = from, Progress = 1 };
            }
            if (to <= from)
            {
                var body = Arrive(registry, id, world, voyager);
                return _job = job with { Stage = "arrived", Progress = 1, Done = true, Entered = true, NpcId = body?.Value };
            }
            Start(job, world, finish: () => Arrive(registry, id, world, voyager));
            return job;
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
        Start(job, world, finish: () => null);
        return new JumpResponse(View(registry, registry.Find(registry.ActiveId)!), from, job);
    }

    private void Start(MultiverseJobView job, WorldState world, Func<NpcId?> finish)
    {
        bool wasRunning = !_simulation.IsPaused;
        _simulation.Pause();
        _job = job;
        Running = Task.Run(() =>
        {
            try
            {
                Live(job, world);
                lock (_library.Gate)
                {
                    bool enter = !job.Partial && !ReferenceEquals(world, _host.Current);
                    if (enter) _job = _job! with { NpcId = finish()?.Value };
                    _job = _job! with { Stage = enter ? "arrived" : "done", Progress = 1, AtMs = world.CurrentDate.TotalMilliseconds, Done = true, Entered = enter };
                }
            }
            catch (Exception e)
            {
                _job = _job! with { Stage = "failed", Done = true, Failed = true, Error = e.Message };
            }
            finally
            {
                if (wasRunning && _simulation.AdminPause is null) _simulation.Resume();
            }
        });
    }

    /// <summary>Vive <paramref name="world"/> hora a hora até o alvo. O aberto anda com o relógio dele e o portão preso a cada dia; o
    /// parado anda à parte, com relógio próprio, e o portão só na hora de gravar. Determinística: parar no meio e continuar depois dá
    /// o mesmo mundo.</summary>
    private void Live(MultiverseJobView job, WorldState world)
    {
        bool open = ReferenceEquals(world, _host.Current);
        var sink = new BufferingWorldEventSink();
        var arrived = new List<string>();
        var clock = open ? _host.Clock : new WorldClock(ScenarioRunner.DefaultSystems(conversationSessions: new ConversationSessionStore(),
            chronicles: new ChronicleGenerationSystem(), extraordinary: world.Extraordinary), sink: sink);
        if (world.CurrentDate.MillisecondOfHour is > 0 and var past) Step(WorldMillis.PerHour - past);
        Welcome();
        int days = 0;
        while (world.CurrentDate.TotalMilliseconds < job.ToMs)
        {
            Step(WorldMillis.PerHour);
            Welcome();
            if (world.CurrentDate.TotalHours % world.Calendar.HoursPerDay != 0) continue;
            long at = world.CurrentDate.TotalMilliseconds;
            _job = _job! with { AtMs = at, Progress = Math.Round((double)(at - job.FromMs) / Math.Max(1, job.ToMs - job.FromMs), 4) };
            if (++days % SaveEveryDays == 0) Keep();
        }
        Keep();

        void Welcome() // quem estava a caminho chega na hora dele, no meio da história
        {
            if (open) return;
            lock (_library.Gate)
            {
                if (_store.Of(job.UniverseId) is not { Crossings.Count: > 0 } registry) return;
                arrived.AddRange(Receive(registry, job.UniverseId, world, new TickContext(world, world.Rng, world.Scheduler, sink)).Select(a => a.Crossing));
            }
        }

        void Step(int ms)
        {
            if (!open) { clock.Tick(world, ms); return; }
            lock (_library.Gate) clock.Tick(world, ms);
        }

        void Keep()
        {
            lock (_library.Gate)
            {
                if (open) { _library.Save(world); return; }
                _library.SaveDormant(job.UniverseId, world, sink);
                if (_store.Of(job.UniverseId) is not { } registry) return;
                foreach (string crossing in arrived) registry.Arrived(crossing);
                arrived.Clear();
                registry.Simulated(job.UniverseId, world.CurrentDate.TotalMilliseconds);
                _store.Save(registry);
            }
        }
    }
}
