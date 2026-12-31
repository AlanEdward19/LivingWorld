using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Snapshot;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Api.World;

/// <summary>Metadado de um mundo salvo (arquivo <c>{id}.json</c>), fora do estado simulado. Os campos do AD-175 faltam nos
/// arquivos gravados antes dele (nulos ao ler) e são preenchidos na próxima gravação do mundo.</summary>
public sealed record SavedWorldInfo(Guid WorldId, string Name, ulong Seed, long CreatedAt, long CurrentDate, long Population, DateTimeOffset LastSavedAtUtc,
    string? PeriodId = null, long? Year = null, string? Origin = null, DateTimeOffset? LastPlayedAtUtc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedLine? Line = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedUniverse? Universe = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? Kept = null, // #1466: instantes que a poda não apaga
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LifeId = null);

/// <summary>#690 (ADR-0068): onde mora uma linha derivada: no arquivo do universo raiz (<paramref name="FileId"/>), no ramo
/// <paramref name="Branch"/>, saída de <paramref name="ParentId"/> no instante gravado em <paramref name="DivergeTick"/>.</summary>
public sealed record SavedLine(Guid FileId, int Branch, Guid ParentId, long DivergeTick);

/// <summary>#690: o que o cartão guarda de um universo. <paramref name="Bytes"/>: quanto ele ocupa em disco (<paramref name="EventBytes"/>
/// disso é o registro de eventos). Na raiz, <paramref name="Forks"/> e <paramref name="Events"/> são os últimos números já usados: se o
/// registro do multiverso se perder, linha nova não repete número, seed nem ramo de uma que já existiu.</summary>
public sealed record SavedUniverse(long Bytes = 0, long EventBytes = 0, long Forks = 0, long Events = 0);

/// <summary>Item de <c>GET /worlds</c> (AD-175): os campos de antes mais período, ano, quando foi jogado, se é o mundo aberto
/// e a origem (<see cref="SavedWorldLibrary.PlayerOrigin"/> ou <see cref="SavedWorldLibrary.AutomaticOrigin"/>). <paramref name="Unopenable"/>
/// (#1437): por que o mundo não abre, em frase para o jogador; ausente = abre. <paramref name="UnopenableCause"/>: "version" (só se apaga), "busy"
/// (tenta-se de novo) ou "file" (nem uma coisa nem outra).</summary>
public sealed record SavedWorldSummary(Guid WorldId, string Name, ulong Seed, long CreatedAt, long CurrentDate, long Population,
    DateTimeOffset LastSavedAtUtc, string PeriodId, string PeriodName, long Year, DateTimeOffset LastPlayedAtUtc, bool IsCurrent, string Origin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Unopenable = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnopenableCause = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LifeId = null); // #1435: a vida do Modo carreira com que ele começou

public enum RenameOutcome { Renamed, NotFound, Duplicate, Unopenable }

/// <summary>Catálogo operacional; cada entrada reutiliza o formato de snapshot e o repositório existentes.</summary>
public sealed partial class SavedWorldLibrary : IDisposable
{
    private sealed record Entry(SqliteConnection Connection, WorldDbContext Context, SqliteWorldRepository Repository, PersistentWorldRunner Runner, ColdTierPersistence? ColdTier, BranchLine Line);
    private readonly string? _directory;
    private readonly Dictionary<Guid, SavedWorldInfo> _info = new();
    private readonly Dictionary<Guid, Entry> _entries = new();
    private readonly BufferingWorldEventSink _sink;
    private readonly TimeProvider _time;
    private Guid _current;
    public const string PlayerOrigin = "player";
    public const string AutomaticOrigin = "automatic";
    /// <summary>Seed do mundo inicial que a API cria sozinha (<c>Program.cs</c>): só decide a origem de um arquivo gravado antes
    /// do AD-175, que não a guardava.</summary>
    public const ulong BootstrapSeed = 1;
    public object Gate { get; } = new();

    /// <summary>Pasta dos saves (nula em memória): o registro de comandos do jogador fica ao lado (AD-197a, ADR-0048).</summary>
    public string? WorldsDirectory => _directory;
    public Guid CurrentId { get { lock (Gate) return _current; } }
    public PersistentWorldRunner Runner => _entries[_current].Runner;
    public IWorldRepository Repository => _entries[_current].Repository;

    /// <param name="time">O relógio de quem joga: a data do cartão e a do nome padrão.</param>
    public SavedWorldLibrary(string? directory, BufferingWorldEventSink sink, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _directory = directory;
        _sink = sink;
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        foreach (string file in Directory.EnumerateFiles(directory, "*.json"))
        {
            // #222: só o cartão do mundo ({id}.json); o registro do jogador ({id}.players.base.json) mora na mesma pasta e não é cartão
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var id)) continue;
            var info = ReadCard(file, id);
            if (_lostCards.Contains(id) || File.Exists(DatabasePath(info.Line?.FileId ?? id))) _info.TryAdd(id, info);
        }
        foreach (var id in _info.Keys.Where(IsMarked)) _unopenable.Add(id);
    }

    /// <summary>O mundo com que a API liga: o último aberto; se ele não abre, o seguinte mais recente (#1437); sem nenhum, <paramref name="legacy"/>.</summary>
    /// <param name="legacyRepository">De onde vem a história de <paramref name="legacy"/>; nulo = ele acabou de nascer.</param>
    public WorldState Initialize(WorldState legacy, IWorldRepository? legacyRepository)
    {
        lock (Gate)
        {
            RecoverCards();
            var marked = Marked();
            foreach (var active in Candidates(marked))
            {
                if (RestoreAtStart(active, wait: active == marked) is not { } restored) continue;
                _current = active;
                _keepMark = _busy.Contains(marked);
                ApplyStoredName(active, restored);
                Guarded(active, () => Touch(restored, saved: false));
                return restored;
            }
            _keepMark = _busy.Contains(marked);
            if (Contains(legacy.Seed) || !SetOrphanAside(legacy.Seed)) (legacy, legacyRepository) = (FreshWorld(), null);
            _current = WorldIdentity.WorldIdFor(legacy.Seed);
            var entry = Open(_current);
            // Importa pelo contrato do repositório, sem copiar tabelas nem usar backup exclusivo do provider.
            WorldEvent[] events = legacyRepository is null ? [] : [.. legacyRepository.LoadEvents(BranchId.Root).Select(ToEvent)];
            entry.Repository.SaveSnapshotWithEvents(BranchId.Root, legacy.CurrentDate.TotalHours, "",
                WorldSnapshot.CanonicalHash(legacy), WorldSnapshot.VolatileHash(legacy), events, PositionalSnapshot.EncodeFull(legacy, out _));
            entry.ColdTier?.Save(legacy.ColdArchive.AllNpcSummaries, legacy.Calendar);
            RecordInfo(legacy, AutomaticOrigin);
            return legacy;
        }
    }

    private static WorldEvent ToEvent(LivingWorld.Infrastructure.Records.EventLogRecord e) =>
        new(e.Tick, Enum.Parse<WorldEventKind>(e.Kind), e.Payload, e.EventId ?? 0, e.CauseEventId, e.SourceSystem ?? "Unknown");

    /// <summary>Os eventos do mundo aberto dos tipos pedidos, com as causas deles: os já gravados e os que ainda esperam a próxima
    /// gravação (#125). Numa linha derivada (#690), os dela e, das linhas de cima, só o que foi vivido antes de ela se separar.</summary>
    public IReadOnlyList<WorldEvent> EventsWithCauses(IReadOnlyCollection<WorldEventKind> kinds)
    {
        lock (Gate)
        {
            FinishDailySave(wait: true); // os eventos do dia já saíram da memória e só chegam ao banco aqui
            int depth = LivingWorld.Domain.History.CausalRules.Default.MaxCauseChainDepth;
            var pending = _sink.Pending();
            var waiting = pending.Select(e => e.EventId).ToHashSet();
            var before = pending.Where(e => e.CauseEventId is { } cause && !waiting.Contains(cause)).Select(e => e.CauseEventId!.Value).ToHashSet(); // a causa já gravada do que ainda espera
            var names = kinds.Select(k => k.ToString()).ToList();
            var told = pending.ToList();
            var known = waiting;
            (long upTo, long first) = (long.MaxValue, long.MaxValue);
            for (var line = _entries[_current].Line; line is not null; line = line.Parent)
            {
                var lived = line.Repository.LoadEventsWithCauses(line.Branch, names, depth, before, upTo, first).Select(ToEvent).ToList();
                told.InsertRange(0, lived);
                known.UnionWith(lived.Select(e => e.EventId));
                before = [.. before.Concat(lived.Select(e => e.CauseEventId ?? 0)).Where(id => id != 0 && !known.Contains(id))]; // a causa que ficou na linha de cima
                if (line.DivergeTick is { } split && split <= upTo) (upTo, first) = (split, PersistentWorldRunner.FirstEventOf(line, split)); // na hora da separação, a mãe seguiu com os mesmos números
            }
            return told;
        }
    }

    public IReadOnlyList<SavedWorldInfo> List()
    {
        lock (Gate) return _info.Values.OrderByDescending(w => w.LastSavedAtUtc).ThenBy(w => w.WorldId).ToArray();
    }
    /// <summary>Lista de <c>GET /worlds</c>; <paramref name="periodName"/> traduz o id do período no nome do cartão.</summary>
    public IReadOnlyList<SavedWorldSummary> Summaries(Func<string, string> periodName)
    {
        lock (Gate)
        {
            foreach (var id in _lostCards.Where(_busy.Contains).ToArray()) CardIsBack(id, tries: 1);
            return [.. List().Select(w =>
            {
                var trouble = Trouble(w.WorldId);
                string period = w.PeriodId ?? "";
                return new SavedWorldSummary(w.WorldId, w.Name, w.Seed, w.CreatedAt, w.CurrentDate, w.Population, w.LastSavedAtUtc,
                    period, period == "" ? "" : periodName(period),
                    w.Year ?? w.CurrentDate / LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultCalendar.HoursPerYear,
                    w.LastPlayedAtUtc ?? w.LastSavedAtUtc, w.WorldId == _current,
                    w.Origin ?? (w.Seed == BootstrapSeed ? AutomaticOrigin : PlayerOrigin), trouble?.Text, trouble?.Cause, w.LifeId);
            }), .. _loose];
        }
    }

    /// <summary>Grava o mundo aberto agora (o mesmo instantâneo do laço a cada 24 ticks) e devolve o metadado gravado.</summary>
    public SavedWorldInfo SaveNow(WorldState world)
    {
        lock (Gate)
        {
            Save(world);
            return _info[WorldIdentity.WorldIdFor(world.Seed)];
        }
    }

    /// <summary>Troca o nome de um mundo salvo. O nome é metadado volátil (fora do hash canônico): no mundo aberto vale na
    /// hora; num mundo fechado fica no catálogo e é aplicado ao carregá-lo.</summary>
    public RenameOutcome Rename(Guid id, string name, WorldHost host)
    {
        lock (Gate)
        {
            FinishDailySave(wait: true); // o cartão pendente leva o nome de antes
            if (!_info.TryGetValue(id, out var info)) return RenameOutcome.NotFound;
            if (Trouble(id) is not null) return RenameOutcome.Unopenable;
            if (_info.Values.Any(w => w.WorldId != id && string.Equals(w.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                return RenameOutcome.Duplicate;
            if (id == _current) host.Current.Rename(name);
            var renamed = info with { Name = name };
            if (_directory is not null) WriteAtomic(Path.Combine(_directory, $"{id:D}.json"), JsonSerializer.Serialize(renamed));
            _info[id] = renamed;
            if (id != _current) Adopted?.Invoke(id); // a cópia montada ainda leva o nome de antes
            return RenameOutcome.Renamed;
        }
    }

    public SavedWorldSummary? Summary(Guid id, Func<string, string> periodName) =>
        Summaries(periodName).FirstOrDefault(w => w.WorldId == id);

    public bool Contains(ulong seed)
    {
        lock (Gate) return _info.ContainsKey(WorldIdentity.WorldIdFor(seed));
    }
    public void Save(WorldState world)
    {
        lock (Gate)
        {
            FinishDailySave(wait: true);
            var id = WorldIdentity.WorldIdFor(world.Seed);
            Open(id);
            _current = id;
            var ready = Runner.Prepare(world, _sink);
            Runner.Commit(ready);
            _refusedAt = null;
            RecordInfo(world);
            if (world.Multiverse is not null) Weigh(id, ready.EventBytes);
            Saved?.Invoke(id, world);
        }
    }

    /// <summary>#156: o save diário do laço. O tick só espera o mundo ser congelado; o bloco e os hashes são codificados ao lado e
    /// <see cref="FinishDailySave"/>, chamado a cada ciclo na mesma thread, grava no banco e só depois no catálogo.</summary>
    public void SaveDaily(WorldState world)
    {
        lock (Gate)
        {
            if (_dailySave is { } begun && ReferenceEquals(begun.World, world) && begun.Info.CurrentDate == world.CurrentDate.TotalHours) return; // quem atendeu a virada já o começou
            try { FinishDailySave(wait: true); }
            catch (Exception error) when (SaveFailed is not null) { SaveFailed(error); } // o que ele levava vai neste, que é mais novo
            var id = WorldIdentity.WorldIdFor(world.Seed);
            Open(id);
            _current = id;
            var runner = Runner;
            runner.SnapshotBehind(world, _sink);
            _dailySave = (runner, CardOf(world), world);
        }
    }

    private (PersistentWorldRunner Runner, SavedWorldInfo Info, WorldState World)? _dailySave;

    /// <summary>Há um save do dia por confirmar. Só com o <see cref="Gate"/>.</summary>
    internal bool SavingDay => _dailySave is not null;

    /// <summary>Quem ouve a recusa de um save que outro mais novo já substitui: o laço, enquanto está no ar. Sem ele, ela sobe a quem pediu.</summary>
    public Action<Exception>? SaveFailed { get; set; }

    /// <summary>O laço está no ar e confirma sozinho, a cada ciclo, o save que começou: quem depende dele não precisa parar o mundo à espera.</summary>
    internal bool LoopRuns => SaveFailed is not null;

    private long? _refusedAt;

    /// <summary>#691: o banco recusou um save. O mundo aberto se grava de novo, como está agora e com os eventos daquele, sem esperar o dia seguinte: o que alguém pediu (e já ouviu que
    /// valeu) não se perde. Uma tentativa a cada dois segundos, para um disco que segue ruim não prender o relógio.</summary>
    public void SaveRefused(WorldState world)
    {
        lock (Gate)
        {
            if (_refusedAt is not { } at || _dailySave is not null || System.Diagnostics.Stopwatch.GetElapsedTime(at) < RefusedWait) return;
            _refusedAt = null;
            SaveDaily(world);
        }
    }

    public TimeSpan RefusedWait { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>#691: o tick em curso é do laço, que grava o dia logo depois da virada e a cada ciclo confirma o que terminou. Quem atende a virada pode começar
    /// esse mesmo save e deixar para <see cref="Saved"/> o que depende dele, em vez de parar o mundo com uma gravação inteira. Só com o <see cref="Gate"/>.</summary>
    public bool SavesDay { get; private set; }

    /// <summary>Um tick do laço (<see cref="SavesDay"/>).</summary>
    public T DuringLoop<T>(Func<T> tick)
    {
        lock (Gate)
        {
            SavesDay = true;
            try { return tick(); }
            finally { SavesDay = false; }
        }
    }

    /// <summary>Confirma o save diário que terminou de codificar; com <paramref name="wait"/>, espera por ele.</summary>
    public void FinishDailySave(bool wait = false)
    {
        lock (Gate)
        {
            if (_dailySave is not { } save) return;
            try
            {
                if (!save.Runner.CommitFinished(wait)) return;
            }
            catch
            {
                _dailySave = null; // a falha do banco sobe uma vez, e o catálogo não anuncia o que não foi gravado
                _refusedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                throw;
            }

            _dailySave = null;
            _refusedAt = null;
            var id = save.Info.WorldId;
            // o cartão pode ter andado enquanto o bloco era codificado (os números do multiverso nunca voltam atrás)
            Write(save.Info with { Universe = _info.GetValueOrDefault(id)?.Universe ?? save.Info.Universe });
            if (save.World.Multiverse is not null) Weigh(id, save.Runner.LastEventBytes);
            Saved?.Invoke(id, save.World);
        }
    }

    private void RecordInfo(WorldState world, string? origin = null, string? life = null) => Write(CardOf(world, origin, life));

    private SavedWorldInfo CardOf(WorldState world, string? origin = null, string? life = null)
    {
        var id = WorldIdentity.WorldIdFor(world.Seed);
        var now = _time.GetUtcNow();
        _info.TryGetValue(id, out var previous);
        if (string.IsNullOrWhiteSpace(world.Name)) // #225: nada de "Mundo sem nome": o nome guardado ou a cidade e o dia em que nasceu
            world.Rename(previous is { } known && !string.IsNullOrWhiteSpace(known.Name) ? known.Name : DefaultName(world, id, now));
        return new SavedWorldInfo(id, world.Name, world.Seed, 0, world.CurrentDate.TotalHours,
                world.Npcs.Count(n => n.IsAlive) + world.Cities.Sum(c => c.AggregatePool.Count), now,
                world.PeriodId, world.CurrentDate.Year,
                origin ?? previous?.Origin ?? (world.Seed == BootstrapSeed ? AutomaticOrigin : PlayerOrigin), now, previous?.Line, previous?.Universe, previous?.Kept, life ?? previous?.LifeId);
    }

    /// <summary>#225: nome de um mundo que nasceu sem nome (o inicial da API, um criado por fora do jogo): a primeira cidade e o dia
    /// em que foi gravado pela primeira vez ("Galmor · 13/12/2026"); repetido, ganha " (2)", " (3)"… O nome
    /// não entra no hash canônico do próprio mundo (<see cref="WorldState.Name"/> é volátil), mas entra no de quem colide com ele: a incursão guarda o nome do
    /// outro (<c>WorldIncursion.OtherName</c>, #691). Quem compara mundos de duas execuções dá um nome fixo antes.</summary>
    internal string DefaultName(WorldState world, Guid id, DateTimeOffset now)
    {
        string place = world.Cities.Select(c => c.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Mundo";
        place = char.ToUpperInvariant(place[0]) + place[1..]; // a vila dos presets se chama "vila"
        string name = $"{place} · {now.ToLocalTime().ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
        string candidate = name;
        for (int n = 2; _info.Values.Any(w => w.WorldId != id && string.Equals(w.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{name} ({n})";
        return candidate.Length <= 40 ? candidate : candidate[..40];
    }

    /// <summary>Ao abrir um mundo sem gravá-lo (início da API): marca quando foi jogado e completa período e ano.</summary>
    private void Touch(WorldState world, bool saved)
    {
        var id = WorldIdentity.WorldIdFor(world.Seed);
        if (saved || !_info.TryGetValue(id, out var info)) return;
        if (string.IsNullOrWhiteSpace(info.Name)) // #225: o mundo gravado sem nome ganha o padrão ao abrir
            world.Rename(DefaultName(world, id, _time.GetUtcNow()));
        Write(info with
        {
            Name = world.Name,
            PeriodId = world.PeriodId,
            Year = world.CurrentDate.Year,
            LastPlayedAtUtc = _time.GetUtcNow(),
            Origin = info.Origin ?? (world.Seed == BootstrapSeed ? AutomaticOrigin : PlayerOrigin),
        });
    }

    /// <summary>Nome dado em "Renomear" com o mundo fechado: o catálogo vale sobre o nome guardado no instantâneo.</summary>
    private void ApplyStoredName(Guid id, WorldState world)
    {
        if (_info.TryGetValue(id, out var info) && info.Name != world.Name) world.Rename(info.Name);
    }

    private void Write(SavedWorldInfo info)
    {
        var id = info.WorldId;
        if (_directory is not null)
        {
            WriteAtomic(Path.Combine(_directory, $"{id:D}.json"), JsonSerializer.Serialize(info));
            if (!_keepMark) WriteAtomic(Path.Combine(_directory, "current"), id.ToString("D"));
        }
        _info[id] = info;
    }

    public bool Create(WorldHost host, SimulationHost simulation, WorldState world, WorldClock clock, string? life = null)
    {
        Settling?.Invoke();
        lock (Gate)
        {
            if (Contains(world.Seed)) return false;
            RefuseIfMoving();
            if (!SetOrphanAside(world.Seed)) throw new WorldBusyException(BusyFileText); // #1437: um .db sem ficha não recebe o mundo novo por cima
            _keepMark = false;
            Save(host.Current);
            var id = WorldIdentity.WorldIdFor(world.Seed);
            var entry = Open(id);
            // A falha de persistência do novo mundo não troca o mundo corrente nem seu identificador.
            var preparedClock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, _sink);
            entry.Runner.Snapshot(world, new BufferingWorldEventSink());
            RecordInfo(world, PlayerOrigin, life);
            _current = id;
            host.Replace(world, preparedClock);
            simulation.Resume(); // descarta o teto de pausa pertencente ao mundo anterior
            simulation.ResetRhythmOverrides(); // #256: o Δ manual e o acelerado do admin não passam ao mundo novo
            simulation.Pause();
            return true;
        }
    }
    public bool Load(Guid id, WorldHost host, SimulationHost simulation, Func<WorldState, WorldClock> clockFor)
    {
        Settling?.Invoke();
        lock (Gate)
        {
            if (!_info.ContainsKey(id)) return false;
            RefuseIfMoving();
            if (id == _current) { _keepMark = false; Save(host.Current); simulation.Resume(); simulation.Pause(); return true; }
            var restored = Restore(id); // o que não abre sai daqui, antes de qualquer mudança no mundo aberto
            var preparedClock = clockFor(restored);
            _keepMark = false;
            Save(host.Current);
            ApplyStoredName(id, restored);
            RecordInfo(restored);
            _current = id;
            host.Replace(restored, preparedClock);
            simulation.Resume();
            simulation.ResetRhythmOverrides(); // #256
            simulation.Pause();
            return true;
        }
    }
    public int Delete(Guid id)
    {
        Settling?.Invoke();
        lock (Gate)
        {
            if (id == _current) return 409;
            if (!_info.ContainsKey(id)) return 404;
            if (Trouble(id) is { Cause: not VersionCause }) return 409; // #1437: o mundo pode estar bom; não se apaga o que não se conseguiu ler
            if (Moving?.Invoke() is not null || Held?.Invoke(id) is not null) return 409;
            if (_info[id].Line is not null) return DeleteLine(id);
            // as linhas moram no arquivo da raiz: a raiz só sai com todas elas, e nunca com uma aberta
            if (_info[_current].Line?.FileId == id) return 409;
            foreach (var line in _info.Values.Where(w => w.Line?.FileId == id).ToArray()) Forget(line.WorldId);
            if (_entries.Remove(id, out var entry)) { entry.Context.Dispose(); entry.Connection.Dispose(); }
            if (_directory is not null)
            {
                // Remover metadados primeiro torna a exclusão invisível ao catálogo mesmo se a limpeza for interrompida.
                File.Delete(Path.Combine(_directory, $"{id:D}.json"));
                File.Delete(MarkPath(id));
                foreach (string suffix in new[] { "", "-journal", "-wal", "-shm", ".coldtier" }) File.Delete(DatabasePath(id) + suffix);
                File.Delete(Path.Combine(_directory, $"{id:D}.multiverse.json")); // #690
            }
            _info.Remove(id);
            _unopenable.Remove(id);
            _lostCards.Remove(id);
            _busy.Remove(id);
            Deleted?.Invoke(id);
            return 204;
        }
    }
    private Entry Open(Guid id)
    {
        if (_entries.TryGetValue(id, out var found)) return found;
        if (_info.TryGetValue(id, out var known) && known.Line is { } line) return OpenLine(id, line);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _directory is null ? ":memory:" : DatabasePath(id),
            Pooling = false,
        }.ToString());
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        try
        {
            connection.Open();
            Migrate(id, context);
        }
        catch // o arquivo que não abre não fica preso
        {
            context.Dispose();
            connection.Dispose();
            throw;
        }
        var repository = new SqliteWorldRepository(context, resetOnTickZero: false);
        var cold = _directory is null ? null : new ColdTierPersistence(DatabasePath(id) + ".coldtier");
        found = new(connection, context, repository, null!, cold, new BranchLine(repository, BranchId.Root, cold: cold) { Kept = known?.Kept ?? [] });
        found = found with { Runner = new PersistentWorldRunner(repository, BranchId.Root, 24, cold, found.Line) };
        _entries.Add(id, found);
        // a raiz precisa conhecer as filhas antes de gravar: é ela que guarda a base de quem divergiu no instante regravado
        foreach (var child in _info.Values.Where(w => w.Line?.FileId == id).OrderBy(w => w.Line!.Branch).ToArray()) OpenLine(child.WorldId, child.Line!);
        return found;
    }
    private string DatabasePath(Guid id) => Path.Combine(_directory!, $"{id:D}.db");
    private static void WriteAtomic(string path, string text)
    {
        using (var stream = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true); // #1437: sem isto, uma queda de energia deixa o cartão vazio com o banco inteiro
        }
        File.Move(path + ".tmp", path, overwrite: true);
    }
    /// <summary>A parada do host: grava o mundo aberto e fecha todo banco. Um save diário pendente que o banco recuse é avisado em
    /// <paramref name="pendingRefused"/> e não impede o save final, que leva também os eventos dele.</summary>
    public void Close(WorldState world, Action<Exception> pendingRefused)
    {
        lock (Gate)
        {
            try
            {
                try { FinishDailySave(wait: true); }
                catch (Exception error) { pendingRefused(error); }
                Save(world);
            }
            finally { Dispose(); }
        }
    }

    public void Dispose()
    {
        try { FinishDailySave(wait: true); }
        finally // o banco que recusou o save não fica aberto; as linhas usam a conexão da raiz delas
        {
            foreach (var entry in _entries.Values.Where(e => e.Line.Parent is null)) { entry.Context.Dispose(); entry.Connection.Dispose(); }
        }
    }
}
