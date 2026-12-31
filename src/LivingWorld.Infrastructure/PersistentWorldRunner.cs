using System.Text.Json;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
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
    private Frozen? _pending;
    private long? _savedTick; // o instante que este objeto deixou ou leu por último no banco; nulo = nenhum, ou a gravação falhou
    private IReadOnlyList<WorldEvent> _unsaved = []; // de uma gravação que o banco recusou: vão na próxima

    /// <summary>Uma gravação congelada numa fronteira: o bloco, os hashes e o arquivo frio ainda sendo codificados, e tudo o mais que a
    /// transação leva, já copiado do mundo daquele tick.</summary>
    private sealed record Frozen(
        long Tick, long? BaseTick, Task<(SnapshotWrite Write, byte[]? Cold)> Encoding, IReadOnlyList<WorldEvent> Events, WorldCalendar Calendar, InstantRules? Instants);

    /// <summary>Quanto os eventos da última gravação confirmada ocupam (<see cref="PreparedSnapshot.EventBytes"/>).</summary>
    public long LastEventBytes { get; private set; }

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
                    _pending = Freeze(world, sink, background: true);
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
        lock (_repositoryGate) Commit(Prepare(world, sink));
    }

    /// <summary>A parte cara da gravação: serializa o mundo e o arquivo frio, sem tocar o banco (salvo se faltava confirmar uma gravação de
    /// <see cref="SnapshotBehind"/>). Um mundo que só este chamador conhece pode ser preparado fora de qualquer trava; a seguir vem sempre
    /// <see cref="Commit"/>.</summary>
    public PreparedSnapshot Prepare(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            return Finish(Freeze(world, sink, background: false));
        }
    }

    /// <summary>Gravação do laço ao vivo (#156): congela o mundo agora e codifica ao lado; quem chama confirma com
    /// <see cref="CommitFinished"/> nos ciclos seguintes. Qualquer outra operação deste objeto confirma antes o que falta.</summary>
    public void SnapshotBehind(WorldState world, BufferingWorldEventSink sink)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            _pending = Freeze(world, sink, background: true);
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

    /// <summary>Copia do mundo tudo o que a gravação leva. Só entra com a anterior já terminada (<see cref="Finish"/>): a escolha entre
    /// base e diff depende do tamanho do último bloco.</summary>
    private Frozen Freeze(WorldState world, BufferingWorldEventSink sink, bool background)
    {
        IReadOnlyList<WorldEvent> events = EventLogCompactor.Compact(sink.DrainAll(), world.Calendar);
        if (_unsaved.Count > 0) (events, _unsaved) = ([.. _unsaved, .. events], []);
        long tick = world.CurrentDate.TotalHours;
        bool inherited = _inheritedLimit > 0;
        // base nova: mundo novo ou diferente, tick zero, ou 12 diffs depois da última; senão, diff sobre a base. A linha derivada
        // segue sobre a base da mãe enquanto divergiu pouco (ADR-0068). A virada do mês de um mundo com linhas é base: sobrevive à poda sozinha
        bool full = _base is null || (inherited
            ? !_base.FitsBranch(world) || _lastBlock > _inheritedLimit
            : tick == 0 || !_base.Fits(world) || _diffsSinceBase >= DiffsPerBase || (world.Multiverse is not null && InstantGrid.IsMonthTurn(world.Calendar, tick)));
        var cold = coldTier is null ? null : OwnCold(world);
        if (cold is not null && background) cold = new Dictionary<long, ColdTierArchive.NpcSummary>(cold);

        // o mundo é serializado uma vez para o bloco e os dois hashes (#156)
        var frozen = PositionalSnapshot.Freeze(world, full ? null : _base);
        var calendar = world.Calendar;
        (SnapshotWrite, byte[]?) Encode()
        {
            using (frozen) return (frozen.Encode(), cold is null ? null : ColdTierPersistence.Encode(cold, calendar, coldTier!.Codec));
        }

        Task<(SnapshotWrite, byte[]?)> encoding;
        if (background) encoding = Task.Run(Encode);
        else
            try { encoding = Task.FromResult(Encode()); }
            catch (Exception error) { encoding = Task.FromException<(SnapshotWrite, byte[]?)>(error); }
        return new Frozen(tick, full ? null : _base!.Tick, encoding, events, calendar, world.Multiverse?.Rules.Instants);
    }

    /// <summary>Espera a codificação e leva adiante a cadeia de diffs.</summary>
    private PreparedSnapshot Finish(Frozen frozen)
    {
        try
        {
            var (write, cold) = frozen.Encoding.GetAwaiter().GetResult();
            if (frozen.BaseTick is null)
            {
                _diffsSinceBase = 0;
                _inheritedLimit = 0;
                _base = write.NewBase;
            }
            else _diffsSinceBase++;
            _lastBlock = write.Block.Length;
            return new PreparedSnapshot(frozen.Tick, write, frozen.BaseTick, frozen.Events, cold, frozen.Calendar, frozen.Instants);
        }
        catch
        {
            Refused(frozen.Events);
            throw;
        }
    }

    private void CommitPending()
    {
        if (_pending is not { } pending) return;
        _pending = null;
        Commit(Finish(pending));
    }

    /// <summary>A base pode não ter chegado ao banco: a próxima gravação recomeça completa, e leva os eventos desta.</summary>
    private void Refused(IReadOnlyList<WorldEvent> events)
    {
        _base = null;
        _savedTick = null;
        _unsaved = events;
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
                Refused(ready.Events);
                throw;
            }
            _savedTick = ready.Tick;
            LastEventBytes = ready.EventBytes;
            if (ready.Cold is { } cold) coldTier!.Write(cold);
            if (line is not null && ready.Instants is { } rules && InstantGrid.IsMonthTurn(ready.Calendar, ready.Tick))
                line.Prune(ready.Calendar, rules, ready.Tick, _base?.Tick);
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
            CommitPending();
            if ((tick is { } at ? repository.LoadSnapshotAt(branch, at) : repository.LoadLatestSnapshot(branch)) is not { } record) return null;
            byte[]? block = null;
            bool own = true;
            if (record.BaseTick is { } from)
                (block, own) = line is null ? (repository.LoadSnapshotAt(branch, from)?.Binary, true) : line.FindBase(from);
            return new SnapshotBlocks(record, block, !own, line?.ReadCold() ?? (coldTier is null ? [] : [new ColdBlock(coldTier.ReadBytes(), long.MaxValue)]));
        }
    }

    /// <summary>O último instante no banco é o de <paramref name="tick"/> e foi este objeto que o deixou ou leu? Falso se a gravação falhou ou se outra, mais nova, chegou lá.</summary>
    public bool IsAt(long tick)
    {
        lock (_repositoryGate) return _pending is null && _savedTick == tick && line?.Repository.LatestTick(branch) == tick;
    }

    /// <summary>As próximas gravações deste ramo continuam a partir de <paramref name="restored"/>.</summary>
    public WorldState Adopt(RestoredWorld restored)
    {
        lock (_repositoryGate)
        {
            CommitPending();
            _unsaved = []; // o mundo volta ao que está no disco
            _diffsSinceBase = 0;
            _savedTick = restored.World.CurrentDate.TotalHours;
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

    /// <summary>O número a partir do qual os eventos já são só da linha derivada, e não da mãe: o que o instante da separação deixou por usar, ou o do
    /// primeiro evento que a linha gravou, o que vier antes (gravar de novo naquela hora adianta o contador do instante, e ele pode ter sido podado).</summary>
    public static long FirstEventOf(BranchLine line, long split)
    {
        long first = line.Repository.FirstEventId(line.Branch) ?? long.MaxValue;
        var blocks = new PersistentWorldRunner(line.Repository, line.Branch, 1, line: line).Read(split);
        if (blocks?.Record is { Binary: { } block } record && record.Tick == split
            && PositionalSnapshot.ReadProperty(block, record.BaseTick, _ => blocks.Base, nameof(WorldState.NextHistoryEventId)) is { } next)
            return Math.Min(first, next.Deserialize<long>(WorldSnapshot.PersistedJson));
        return first;
    }

    /// <summary>Os fatos de gente de um instante lido, com o nome e o nascimento de quem está gravado ali, sem montar o mundo (um universo dormente é consultado sem acordar). De quem era
    /// cada morte antiga (#856) dizem as pessoas gravadas ali e, de quem já foi para o arquivo frio, os outros fatos.</summary>
    internal static LinePast PastOf(SnapshotBlocks blocks)
    {
        if (blocks.Record.Binary is not { } block) return LinePast.Empty;
        var tree = PositionalSnapshot.ReadTree(block, blocks.Record.BaseTick, _ => blocks.Base);
        T? Read<T>(string name) => tree[name] is { } node ? node.Deserialize<T>(WorldSnapshot.PersistedJson) : default;
        var facts = Read<List<Fact>>(nameof(WorldState.Facts)) ?? [];
        var people = (Read<List<StoredPerson>>(nameof(WorldState.Npcs)) ?? []).ToDictionary(p => p.Id.Value);
        PeopleHistory.Life Life(long id) => people.TryGetValue(id, out var person) ? new PeopleHistory.Life(true, person.DeathDate?.TotalHours) : default;
        var creatures = PeopleHistory.OfCreatures(facts, Read<long>(nameof(WorldState.NextNpcId)), Read<WorldCalendar>(nameof(WorldState.Calendar))!, Life);
        return new LinePast(creatures.Count == 0 ? facts : [.. facts.Where(f => !creatures.Contains(f.Id))], people.ToDictionary(p => p.Key, p => (p.Value.Name, p.Value.BirthDate)),
            people.ToDictionary(p => p.Key, p => p.Value.City),
            (Read<List<StoredCity>>(nameof(WorldState.Cities)) ?? []).ToDictionary(c => c.Id, c => (IReadOnlySet<FactId>)(c.CanonSlots ?? []).Select(s => s.OriginFactId).ToHashSet()),
            Read<StoredTravelers>(nameof(WorldState.Multiverse))?.Travelers ?? []);
    }

    private sealed record StoredPerson(NpcId Id, string Name, WorldDate BirthDate, WorldDate? DeathDate, CityId City);
    private sealed record StoredCity(CityId Id, List<ReportState>? CanonSlots);
    private sealed record StoredTravelers(List<TravelerLink>? Travelers);
}
