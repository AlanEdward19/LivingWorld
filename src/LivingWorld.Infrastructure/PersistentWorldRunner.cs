using System.Text.Json;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Infrastructure;

/// <summary>Orquestra tick + persistência: a simulação roda inteiramente em memória e
/// o repositório só é chamado nas fronteiras de snapshot — nunca dentro do laço de tick.</summary>
public sealed class PersistentWorldRunner(
    IWorldRepository repository, BranchId branch, long snapshotIntervalTicks, ColdTierPersistence? coldTier = null,
    BranchLine? line = null)
{
    private const int DiffsPerBase = 12;
    private readonly object _repositoryGate = new();
    private SnapshotBase? _base;
    private int _diffsSinceBase;
    private long _inheritedLimit, _lastBlock; // #690: base da mãe vale até o diff passar de metade dela; 0 = base própria

    /// <summary>Roda <paramref name="ticks"/> ticks, salvando a cada <c>snapshotIntervalTicks</c>.
    /// <paramref name="clock"/> precisa ter sido construído com <paramref name="sink"/> para os
    /// eventos de história chegarem ao buffer certo.</summary>
    public void Run(WorldState world, WorldClock clock, BufferingWorldEventSink sink, long ticks)
    {
        for (long i = 0; i < ticks; i++)
        {
            clock.Tick(world);
            if (world.CurrentDate.TotalHours % snapshotIntervalTicks == 0)
                Snapshot(world, sink);
        }
    }

    /// <summary>Salva o estado atual e drena o buffer de eventos — uma transação. O arquivo frio
    /// (<see cref="ColdTierArchive"/>) é salvo na mesma fronteira quando <paramref name="coldTier"/>
    /// foi configurado; sem ele (ex.: banco <c>:memory:</c>), o arquivo frio continua só em
    /// memória, mesmo comportamento de antes desta mudança.</summary>
    public void Snapshot(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            var events = EventLogCompactor.Compact(sink.DrainAll(), world.Calendar);
            long tick = world.CurrentDate.TotalHours;
            long? baseTick = null;
            if (line?.Repository.LatestTick(branch) is { } latest && tick < latest) // rules/database-entities: nada escreve no passado
                throw new InvalidOperationException($"escrita retroativa no {branch}: tick {tick} antes do já gravado {latest}");
            bool inherited = _inheritedLimit > 0;
            // base nova: mundo novo ou diferente, tick zero, ou 12 diffs depois da última; senão, diff sobre a base. A linha derivada
            // segue sobre a base da mãe enquanto divergiu pouco (ADR-0068)
            bool full = _base is null || (inherited
                ? !_base.FitsBranch(world) || _lastBlock > _inheritedLimit
                : tick == 0 || !_base.Fits(world) || _diffsSinceBase >= DiffsPerBase);
            if (full) line?.KeepBaseForForksAt(tick);

            try
            {
                // o mundo é serializado uma vez para o bloco e os dois hashes (#156)
                var write = PositionalSnapshot.Write(world, full ? null : _base);
                if (full)
                {
                    _diffsSinceBase = 0;
                    _inheritedLimit = 0;
                    _base = write.NewBase;
                }
                else
                {
                    baseTick = _base!.Tick;
                    _diffsSinceBase++;
                }

                _lastBlock = write.Block.Length;

                repository.SaveSnapshotWithEvents(
                    branch, tick, string.Empty, write.CanonicalHash, write.VolatileHash, events, write.Block, baseTick);
            }
            catch
            {
                _base = null; // a base pode não ter chegado ao banco: a próxima gravação recomeça completa
                throw;
            }

            coldTier?.Save(world.ColdArchive.AllNpcSummaries, world.Calendar);
        }
    }

    /// <summary>Reidrata o mundo do snapshot mais recente do branch, ou <c>null</c> se nunca
    /// houve um salvo (mundo novo). Reidrata também o arquivo frio quando <paramref name="coldTier"/>
    /// foi configurado.</summary>
    public WorldState? LoadLatest()
    {
        lock (_repositoryGate)
        {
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
        _inheritedLimit = 0;
        if (record.Binary is null)
        {
            _base = null;
            return WorldSnapshot.Deserialize(record.Json);
        }

        var world = PositionalSnapshot.Decode(
            record.Binary, record.Tick, record.BaseTick,
            LoadBase, out var restoredBase);

        // o bloco reconstruído tem de dar o hash canônico gravado com ele: base sobrescrita ou corrompida não passa calada
        if (WorldSnapshot.CanonicalHash(world) != record.CanonicalHash)
            throw new InvalidDataException($"snapshot do tick {record.Tick} não reconstrói o hash canônico gravado");

        // base nova na próxima gravação quando o mundo veio de um diff: a cadeia não cresce sem fim a cada reabertura
        // (na linha derivada, o diff sobre a base da mãe continua sobre ela)
        bool onParent = record.BaseTick is { } from && from <= line?.DivergeTick && repository.LoadSnapshotAt(branch, from) is not { BaseTick: null };
        _base = record.BaseTick is null || onParent ? restoredBase : null;
        if (onParent) InheritBase(record.BaseTick!.Value, record.Binary.Length);
        return world;
    }

    private byte[]? LoadBase(long tick) => line is null ? repository.LoadSnapshotAt(branch, tick)?.Binary : line.LoadBase(tick);

    private void InheritBase(long tick, long lastBlock)
    {
        _inheritedLimit = Math.Max(1, (LoadBase(tick)?.Length ?? 0) / 2);
        _lastBlock = lastBlock;
    }

    /// <summary>Abre esta linha a partir do que a mãe tem gravado em <paramref name="tick"/> (ADR-0068) e grava o primeiro instante dela,
    /// que é só o diff da identidade nova. A mãe não é lida viva nem escrita.</summary>
    public WorldState OpenFork(ulong seed, UniverseLineage lineage, ColdTierPersistence? parentCold = null)
    {
        if (line is not { Parent: { } parent, DivergeTick: { } tick }) throw new InvalidOperationException("só uma linha com mãe se abre de um instante");
        lock (_repositoryGate)
        {
            var record = repository.LoadSnapshotAt(parent.Branch, tick) ?? throw new InvalidDataException($"a linha-mãe não tem snapshot no tick {tick}");
            if (record.Binary is null) throw new InvalidDataException("snapshot antigo, só JSON: salve o mundo antes de ramificar");
            var world = PositionalSnapshot.DecodeFork(record.Binary, record.Tick, record.BaseTick, parent.LoadBase,
                tree => WorldFork.Rewrite(tree, branch, seed, lineage), out _base);
            _inheritedLimit = Math.Max(1, (parent.LoadBase(record.BaseTick ?? tick)?.Length ?? 0) / 2);
            _lastBlock = 0;
            if (parentCold is not null)
                world.ColdArchive.RestoreNpcSummaries(parentCold.Load(world.Calendar)
                    .Where(e => world.Npcs.All(n => n.Id.Value != e.Key) && e.Value.DeathDate is { } death && death.TotalHours <= tick)
                    .ToDictionary());
            Snapshot(world, new BufferingWorldEventSink());
            return world;
        }
    }

    /// <summary>Os fatos do último instante gravado, sem montar o mundo (um universo dormente é consultado sem acordar).</summary>
    public IReadOnlyList<Fact> ReadFacts()
    {
        lock (_repositoryGate)
        {
            if (repository.LoadLatestSnapshot(branch) is not { Binary: { } block } record) return [];
            return PositionalSnapshot.ReadProperty(block, record.BaseTick, LoadBase, nameof(WorldState.Facts))
                ?.Deserialize<List<Fact>>(WorldSnapshot.PersistedJson) ?? [];
        }
    }
}
