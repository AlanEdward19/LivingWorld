using System.Text.Json;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Population.Archive;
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
    private IReadOnlySet<long>? _inheritedCold;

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
        lock (_repositoryGate) Commit(Prepare(world, sink));
    }

    /// <summary>A parte cara da gravação: serializa o mundo e o arquivo frio, sem tocar o banco. Um mundo que só este chamador conhece pode
    /// ser preparado fora de qualquer trava; a seguir vem sempre <see cref="Commit"/>.</summary>
    public PreparedSnapshot Prepare(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            var events = EventLogCompactor.Compact(sink.DrainAll(), world.Calendar);
            long tick = world.CurrentDate.TotalHours;
            bool inherited = _inheritedLimit > 0;
            // base nova: mundo novo ou diferente, tick zero, ou 12 diffs depois da última; senão, diff sobre a base. A linha derivada
            // segue sobre a base da mãe enquanto divergiu pouco (ADR-0068). A virada do mês de um mundo com linhas é base: sobrevive à poda sozinha
            bool full = _base is null || (inherited
                ? !_base.FitsBranch(world) || _lastBlock > _inheritedLimit
                : tick == 0 || !_base.Fits(world) || _diffsSinceBase >= DiffsPerBase || (world.Multiverse is not null && InstantGrid.IsMonthTurn(world.Calendar, tick)));
            try
            {
                // o mundo é serializado uma vez para o bloco e os dois hashes (#156)
                var write = PositionalSnapshot.Write(world, full ? null : _base);
                long? baseTick = null;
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
                return new PreparedSnapshot(tick, write, baseTick, events, coldTier is null ? null : ColdTierPersistence.Encode(OwnCold(world), world.Calendar, coldTier.Codec), world);
            }
            catch
            {
                _base = null;
                throw;
            }
        }
    }

    /// <summary>Leva ao banco o que <see cref="Prepare"/> serializou e, na virada do mês de um mundo com linhas, poda os instantes velhos.</summary>
    public void Commit(PreparedSnapshot ready)
    {
        lock (_repositoryGate)
        {
            try
            {
                if (line?.Repository.LatestTick(branch) is { } latest && ready.Tick < latest) // rules/database-entities: nada escreve no passado
                    throw new InvalidOperationException($"escrita retroativa no {branch}: tick {ready.Tick} antes do já gravado {latest}");
                if (ready.BaseTick is null) line?.KeepBaseForForksAt(ready.Tick);
                repository.SaveSnapshotWithEvents(
                    branch, ready.Tick, string.Empty, ready.Write.CanonicalHash, ready.Write.VolatileHash, ready.Events, ready.Write.Block, ready.BaseTick);
            }
            catch
            {
                _base = null; // a base pode não ter chegado ao banco: a próxima gravação recomeça completa
                throw;
            }
            if (ready.Cold is { } cold) coldTier!.Write(cold);
            if (line is not null && ready.World.Multiverse is { } multiverse && InstantGrid.IsMonthTurn(ready.World.Calendar, ready.Tick))
                line.Prune(ready.World.Calendar, multiverse.Rules.Instants, ready.Tick, _base?.Tick);
        }
    }

    private IReadOnlyDictionary<long, ColdTierArchive.NpcSummary> OwnCold(WorldState world) => _inheritedCold is not { Count: > 0 } inherited
        ? world.ColdArchive.AllNpcSummaries
        : world.ColdArchive.AllNpcSummaries.Where(e => !inherited.Contains(e.Key)).ToDictionary();

    /// <summary>Reidrata o mundo do snapshot mais recente do branch, ou <c>null</c> se nunca
    /// houve um salvo (mundo novo). Reidrata também o arquivo frio quando <paramref name="coldTier"/>
    /// foi configurado. A próxima gravação continua daqui.</summary>
    public WorldState? LoadLatest() => Read() is { } blocks ? Adopt(RestoredWorld.Of(blocks)) : null;

    /// <summary>Reidrata o mundo de um tick específico já salvo (idempotência de replay), só para ler: a cadeia de gravação não muda.</summary>
    public WorldState? LoadAt(long tick) => Read(tick) is { } blocks ? RestoredWorld.Of(blocks).World : null;

    /// <summary>Os bytes do instante <paramref name="tick"/> (o último, sem ele), sem montar nada.</summary>
    public SnapshotBlocks? Read(long? tick = null)
    {
        lock (_repositoryGate)
        {
            if ((tick is { } at ? repository.LoadSnapshotAt(branch, at) : repository.LoadLatestSnapshot(branch)) is not { } record) return null;
            byte[]? block = null;
            bool own = true;
            if (record.BaseTick is { } from)
                (block, own) = line is null ? (repository.LoadSnapshotAt(branch, from)?.Binary, true) : line.FindBase(from);
            return new SnapshotBlocks(record, block, !own, line?.ReadCold() ?? (coldTier is null ? [] : [new ColdBlock(coldTier.ReadBytes(), long.MaxValue)]));
        }
    }

    /// <summary>As próximas gravações deste ramo continuam a partir de <paramref name="restored"/>.</summary>
    public WorldState Adopt(RestoredWorld restored)
    {
        lock (_repositoryGate)
        {
            _diffsSinceBase = 0;
            _base = restored.Base;
            _inheritedLimit = restored.InheritedLimit;
            _lastBlock = restored.LastBlock;
            _inheritedCold = restored.InheritedCold;
            return restored.World;
        }
    }

    /// <summary>Abre esta linha a partir do que a mãe tem gravado na divergência (ADR-0068) e grava o primeiro instante dela, que é só o
    /// diff da identidade nova. A mãe não é lida viva nem escrita.</summary>
    public WorldState OpenFork(string intervention)
    {
        if (line is not { Parent: { } parent, DivergeTick: { } tick }) throw new InvalidOperationException("só uma linha com mãe se abre de um instante");
        var blocks = new PersistentWorldRunner(parent.Repository, parent.Branch, snapshotIntervalTicks, line: parent).Read(tick)
            ?? throw new InvalidDataException($"a linha-mãe não tem snapshot no tick {tick}");
        var world = Adopt(RestoredWorld.Fork(blocks, branch, intervention));
        Snapshot(world, new BufferingWorldEventSink());
        return world;
    }

    /// <summary>Os fatos de um instante lido, sem montar o mundo (um universo dormente é consultado sem acordar).</summary>
    public static IReadOnlyList<Fact> FactsOf(SnapshotBlocks blocks) => blocks.Record.Binary is not { } block ? []
        : PositionalSnapshot.ReadProperty(block, blocks.Record.BaseTick, _ => blocks.Base, nameof(WorldState.Facts))
            ?.Deserialize<List<Fact>>(WorldSnapshot.PersistedJson) ?? [];
}
