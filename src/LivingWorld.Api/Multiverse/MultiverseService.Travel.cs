using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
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
    /// <summary>De quantos em quantos dias a simulação sob demanda grava o que já viveu.</summary>
    private const int SaveEveryDays = 30;
    private MultiverseJobView? _job;

    public MultiverseJobView? Job(Guid id) => _job is { } job && job.JobId == id ? job : null;

    /// <summary>A última simulação sob demanda terminou (os testes esperam por ela; o cliente consulta o andamento).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Volta ao último instante gravado até <paramref name="toMs"/>: abre uma linha nova ali, sem tocar a mãe, e (com
    /// <paramref name="enter"/>) vai para ela. Depois de agora não há o que ramificar: é viver o tempo que falta.</summary>
    public Outcome<JumpResponse> Jump(long toMs, bool enter, string? name, string source)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<JumpResponse>.Refuse(409, OffError);
            if (Busy) return Outcome<JumpResponse>.Refuse(409, "Há uma simulação sob demanda em curso.");
            var world = _host.Current;
            if (toMs > world.CurrentDate.TotalMilliseconds) return Forward(registry, toMs);
            _library.Save(world); // agora também é um instante a que se volta
            var from = _library.Instants(_library.CurrentId).LastOrDefault(i => i.Tick * WorldMillis.PerHour <= toMs, (-1, default));
            if (from.Tick < 0) return Outcome<JumpResponse>.Refuse(404, "toMs: não há instante gravado tão antigo nesta linha");
            if (!MakeRoom(registry)) return Outcome<JumpResponse>.Refuse(409, "Multiverse.MaxUniverses: teto cheio e todos ancorados");
            long number = registry.TakeForkNumber();
            var (info, child) = _library.Fork(from.Owner, from.Tick, $"{source}-{number}",
                UniqueName(string.IsNullOrWhiteSpace(name) ? $"{Short(registry.Find(from.Owner)!.Name)} · linha {number}" : name.Trim()));
            long at = child.CurrentDate.TotalMilliseconds;
            registry.Add(info.WorldId, from.Owner, UniverseKind.Branch, info.Name, child.Seed, child.OriginSeed(), at, at);
            registry.Append("branched", [from.Owner, info.WorldId], info.Name, [at, at]);
            _store.Save(registry);
            if (enter) Arrive(registry, info.WorldId, child);
            return new JumpResponse(View(registry, registry.Find(info.WorldId)!), at, null);
        }
    }

    private static string Short(string name) => name.Length <= 20 ? name : name[..20].TrimEnd();

    /// <summary>Entra em <paramref name="id"/>. Se ele ficou parado, vive antes o que faltou (até o orçamento do cenário por pedido),
    /// em segundo plano; o universo de partida espera em pausa.</summary>
    public Outcome<MultiverseJobView> Enter(Guid id)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<MultiverseJobView>.Refuse(409, OffError);
            if (Busy) return Outcome<MultiverseJobView>.Refuse(409, "Há uma simulação sob demanda em curso.");
            if (registry.Find(id) is not { } target) return Outcome<MultiverseJobView>.Refuse(404, "universo desconhecido");
            if (id == _library.CurrentId) return Outcome<MultiverseJobView>.Refuse(409, "este já é o universo aberto");
            var world = _library.LoadDormant(id);
            long from = world.CurrentDate.TotalMilliseconds;
            long now = registry.NowMs(target) / WorldMillis.PerHour * WorldMillis.PerHour; // a dívida se paga em horas cheias
            long to = Math.Min(now, from + world.Multiverse!.Rules.CatchUpMaxDays * DayMs(world));
            var job = new MultiverseJobView(Guid.NewGuid(), id, "simulating", from, from, Math.Max(from, to), 0, false, false, to < now, false, "");
            if (to <= from)
            {
                Arrive(registry, id, world);
                return _job = job with { Stage = "arrived", Progress = 1, Done = true, Entered = true };
            }
            Start(job, world, finish: () => Arrive(registry, id, world));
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
        Start(job, world, finish: () => { });
        return new JumpResponse(View(registry, registry.Find(registry.ActiveId)!), from, job);
    }

    private void Start(MultiverseJobView job, WorldState world, Action finish)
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
                    if (enter) finish();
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
        var clock = open ? _host.Clock : new WorldClock(ScenarioRunner.DefaultSystems(conversationSessions: new ConversationSessionStore(),
            chronicles: new ChronicleGenerationSystem(), extraordinary: world.Extraordinary), sink: sink);
        if (world.CurrentDate.MillisecondOfHour is > 0 and var past) Step(WorldMillis.PerHour - past);
        int days = 0;
        while (world.CurrentDate.TotalMilliseconds < job.ToMs)
        {
            Step(WorldMillis.PerHour);
            if (world.CurrentDate.TotalHours % world.Calendar.HoursPerDay != 0) continue;
            long at = world.CurrentDate.TotalMilliseconds;
            _job = _job! with { AtMs = at, Progress = Math.Round((double)(at - job.FromMs) / Math.Max(1, job.ToMs - job.FromMs), 4) };
            if (++days % SaveEveryDays == 0) Keep();
        }
        Keep();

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
                registry.Simulated(job.UniverseId, world.CurrentDate.TotalMilliseconds);
                _store.Save(registry);
            }
        }
    }

    /// <summary>Troca o universo aberto. Quem conduz um corpo aqui o solta pela regra da saída (o corpo segue a vida dele); a velocidade
    /// e a pausa continuam como estavam.</summary>
    private void Arrive(MultiverseRegistry registry, Guid id, WorldState world)
    {
        var from = registry.ActiveId;
        _players.ReleaseBodiesOnOpen();
        _library.Switch(id, world, _host, _clockFor(world));
        _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
        registry.Append("entered", [from, id], "");
        _store.Save(registry);
    }
}
