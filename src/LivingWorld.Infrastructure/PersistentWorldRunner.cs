using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Infrastructure;

/// <summary>Orquestra tick + persistência: a simulação roda inteiramente em memória e
/// o repositório só é chamado nas fronteiras de snapshot — nunca dentro do laço de tick.</summary>
public sealed class PersistentWorldRunner(
    IWorldRepository repository, BranchId branch, long snapshotIntervalTicks, ColdTierPersistence? coldTier = null)
{
    private const int DiffsPerBase = 12;
    private readonly object _repositoryGate = new();
    private SnapshotBase? _base;
    private int _diffsSinceBase;
    private PendingWrite? _pending;

    /// <summary>Uma gravação congelada numa fronteira: o bloco e os hashes ainda sendo codificados, e tudo o mais que a
    /// transação leva, já copiado do mundo daquele tick.</summary>
    private sealed record PendingWrite(
        long Tick, long? BaseTick, Task<SnapshotWrite> Encoding, IReadOnlyList<WorldEvent> Events,
        IReadOnlyDictionary<long, ColdTierArchive.NpcSummary>? ColdNpcs, WorldCalendar Calendar);

    /// <summary>Roda <paramref name="ticks"/> ticks, salvando a cada <c>snapshotIntervalTicks</c>.
    /// <paramref name="clock"/> precisa ter sido construído com <paramref name="sink"/> para os
    /// eventos de história chegarem ao buffer certo. Na fronteira só o congelamento do mundo para o relógio: a codificação
    /// corre ao lado dos ticks seguintes e a transação entra na fronteira seguinte (ou no fim), sempre nesta thread e na
    /// ordem dos ticks (#156). O banco segue sem comando algum entre fronteiras; se o processo cair no meio, perde-se
    /// também a gravação ainda não confirmada. Quem precisa do mundo no banco já chama <see cref="Snapshot"/>.</summary>
    public void Run(WorldState world, WorldClock clock, BufferingWorldEventSink sink, long ticks)
    {
        try
        {
            for (long i = 0; i < ticks; i++)
            {
                clock.Tick(world);
                if (world.CurrentDate.TotalHours % snapshotIntervalTicks != 0) continue;
                lock (_repositoryGate)
                {
                    CommitPending();
                    _pending = Begin(world, sink, background: true);
                }
            }
        }
        finally
        {
            lock (_repositoryGate) CommitPending();
        }
    }

    /// <summary>Salva o estado atual e drena o buffer de eventos — uma transação. O arquivo frio
    /// (<see cref="ColdTierArchive"/>) é salvo na mesma fronteira quando <paramref name="coldTier"/>
    /// foi configurado; sem ele (ex.: banco <c>:memory:</c>), o arquivo frio continua só em
    /// memória, mesmo comportamento de antes desta mudança. Ao voltar, está no banco.</summary>
    public void Snapshot(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            _pending = Begin(world, sink, background: false);
            CommitPending();
        }
    }

    /// <summary>Gravação do laço ao vivo (#156): congela o mundo agora e codifica ao lado; quem chama confirma com
    /// <see cref="CommitFinished"/> nos ciclos seguintes. Qualquer outra operação deste objeto confirma antes o que falta.</summary>
    public void SnapshotBehind(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            _pending = Begin(world, sink, background: true);
        }
    }

    /// <summary>Confirma a gravação de <see cref="SnapshotBehind"/> se a codificação já terminou (ou espera por ela, com
    /// <paramref name="wait"/>). <c>true</c> quando nada mais falta gravar.</summary>
    public bool CommitFinished(bool wait = false)
    {
        lock (_repositoryGate)
        {
            if (_pending is { } pending && !wait && !pending.Encoding.IsCompleted) return false;
            CommitPending();
            return true;
        }
    }

    private PendingWrite Begin(WorldState world, BufferingWorldEventSink sink, bool background)
    {
        var events = EventLogCompactor.Compact(sink.DrainAll(), world.Calendar);
        long tick = world.CurrentDate.TotalHours;
        // base nova: mundo novo ou diferente, tick zero, ou 12 diffs depois da última; senão, diff sobre a base
        bool full = tick == 0 || _base is null || !_base.Fits(world) || _diffsSinceBase >= DiffsPerBase;
        var cold = coldTier is null ? null : new Dictionary<long, ColdTierArchive.NpcSummary>(world.ColdArchive.AllNpcSummaries);

        // o mundo é serializado uma vez para o bloco e os dois hashes (#156)
        var frozen = PositionalSnapshot.Freeze(world, full ? null : _base);
        SnapshotWrite Encode()
        {
            using (frozen) return frozen.Encode();
        }

        var encoding = background ? Task.Run(Encode) : Task.FromResult(Encode());
        return new PendingWrite(tick, full ? null : _base!.Tick, encoding, events, cold, world.Calendar);
    }

    /// <summary>Espera a codificação e grava a transação, na thread de quem chama.</summary>
    private void CommitPending()
    {
        if (_pending is not { } pending) return;
        _pending = null;
        try
        {
            var write = pending.Encoding.GetAwaiter().GetResult();
            if (pending.BaseTick is null)
            {
                _diffsSinceBase = 0;
                _base = write.NewBase;
            }
            else _diffsSinceBase++;

            repository.SaveSnapshotWithEvents(
                branch, pending.Tick, string.Empty, write.CanonicalHash, write.VolatileHash, pending.Events, write.Block,
                pending.BaseTick);
        }
        catch
        {
            _base = null; // a base pode não ter chegado ao banco: a próxima gravação recomeça completa
            throw;
        }

        if (pending.ColdNpcs is { } cold) coldTier!.Save(cold, pending.Calendar);
    }

    /// <summary>Reidrata o mundo do snapshot mais recente do branch, ou <c>null</c> se nunca
    /// houve um salvo (mundo novo). Reidrata também o arquivo frio quando <paramref name="coldTier"/>
    /// foi configurado.</summary>
    public WorldState? LoadLatest()
    {
        lock (_repositoryGate)
        {
            CommitPending();
            var record = repository.LoadLatestSnapshot(branch);
            if (record is null) return null;
            var world = Rehydrate(record);
            if (coldTier is not null)
                world.ColdArchive.RestoreNpcSummaries(coldTier.Load(world.Calendar));
            return world;
        }
    }

    /// <summary>Reidrata o mundo de um tick específico já salvo (idempotência de replay). Reidrata
    /// também o arquivo frio quando <paramref name="coldTier"/> foi configurado.</summary>
    public WorldState? LoadAt(long tick)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            var record = repository.LoadSnapshotAt(branch, tick);
            if (record is null) return null;
            var world = Rehydrate(record);
            if (coldTier is not null)
                world.ColdArchive.RestoreNpcSummaries(coldTier.Load(world.Calendar));
            return world;
        }
    }

    /// <summary>Linha antiga (só JSON) pelo leitor JSON; linha nova pelo bloco binário, com a base lida do banco quando
    /// é um diff. A cadeia continua da base reconstruída; JSON antigo recomeça com uma base completa.</summary>
    private WorldState Rehydrate(WorldSnapshotRecord record)
    {
        _diffsSinceBase = 0;
        if (record.Binary is null)
        {
            _base = null;
            return WorldSnapshot.Deserialize(record.Json);
        }

        var world = PositionalSnapshot.Decode(
            record.Binary, record.Tick, record.BaseTick,
            baseTick => repository.LoadSnapshotAt(branch, baseTick)?.Binary, out var restoredBase);

        // o bloco reconstruído tem de dar o hash canônico gravado com ele: base sobrescrita ou corrompida não passa calada
        if (WorldSnapshot.CanonicalHash(world) != record.CanonicalHash)
            throw new InvalidDataException($"snapshot do tick {record.Tick} não reconstrói o hash canônico gravado");

        // base nova na próxima gravação quando o mundo veio de um diff: a cadeia não cresce sem fim a cada reabertura
        _base = record.BaseTick is null ? restoredBase : null;
        return world;
    }
}
