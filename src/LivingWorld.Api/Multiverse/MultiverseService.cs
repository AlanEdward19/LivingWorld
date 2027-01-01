using LivingWorld.Api.Packs;
using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Multiverse;

/// <summary>O multiverso do hospedeiro (#690, ADR-0068): junta o registro (fichas e relógio), a biblioteca (o que está em disco) e o
/// mundo aberto. Só um universo roda por vez; os outros são ficha até alguém entrar. O estado fica sob o <c>Gate</c> da biblioteca, o mesmo
/// do laço do mundo; o que demora (montar um mundo do disco, simular) roda fora dele, num mundo à parte.</summary>
public sealed partial class MultiverseService
{
    public const string OffError = "Multiverse: este mundo não liga o bloco no cenário";
    public const string BusyError = "Há uma travessia ou simulação sob demanda em curso.";
    private readonly WorldHost _host;
    private readonly SavedWorldLibrary _library;
    private readonly SimulationHost _simulation;
    private readonly PlayerCommandGateway _players;
    private readonly PackLibrary _packs;
    private readonly PresentationNameResolver _names;
    private readonly Func<WorldState, WorldClock> _clockFor;
    private readonly MultiverseStore _store;
    private readonly ILogger? _log;
    private readonly LinePastCache _pasts = new();
    private readonly object _doors = new(); // uma travessia por vez; sempre antes do Gate, nunca com ele preso
    private int _moving, _waiting;

    public MultiverseService(WorldHost host, SavedWorldLibrary library, SimulationHost simulation, PlayerCommandGateway players, PackLibrary packs,
        PresentationNameResolver names, Func<WorldState, WorldClock> clockFor, ILogger<MultiverseService>? log = null)
    {
        (_host, _library, _simulation, _players, _packs, _names, _clockFor, _log) = (host, library, simulation, players, packs, names, clockFor, log);
        _store = new MultiverseStore(library.WorldsDirectory);
        library.Saved = OnSaved;
        library.Saving = (_, world) => _asSaved = (world, world.CurrentDate.TotalHours, TravelersOf(world));
        library.SavesEachDay = () => _store.Of(_library.CurrentId) is { } known && (known.Universes.Count() > 1 || known.Crossings.Any() || known.Lost.Any());
        library.Adopted = Restored;
        library.Moving = () => Busy || _moving > 0 || Slicing ? BusyError : null;
        library.Waits = () => Busy || _waiting > 0 || Behind(_host.Current);
        library.Leaving = () => Busy || _waiting > 0;
        library.Settling = Quiet;
        library.Closing = Finish;
        library.Opened = Reopened;
        library.Held = HeldBy;
        library.Deleted = OnDeleted;
        host.OnDayTurned(DayTurned);
        host.OnHourTurned(HourTurned);
        players.LostAbroad = LostAbroad;
        Unharmed(Redo);
        lock (library.Gate) // o processo pode ter caído no meio de uma travessia
            if (Registry() is { } registry && Recover(registry, host.Current, library.ContextOf(host.Current))) library.Save(host.Current);
        Reopened();
    }

    private void Reopened() => Unharmed(() =>
    {
        Redo();
        LeaveEnded();
        Resume();
    });

    private void Unharmed(Action reopen)
    {
        try { reopen(); }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log?.LogError(error, "Um universo parado não abre; o mundo aberto segue sem ele"); // #1437: não derruba o jogo
        }
    }

    /// <summary>Até ser solto, o mundo aberto não é trocado e, com <paramref name="waits"/>, também não anda.</summary>
    private Release Hold(bool waits)
    {
        Interlocked.Increment(ref _moving);
        if (waits) Interlocked.Increment(ref _waiting);
        return new Release(this, waits);
    }

    private sealed class Release(MultiverseService service, bool waits) : IDisposable
    {
        public void Dispose()
        {
            Interlocked.Decrement(ref service._moving);
            if (waits) Interlocked.Decrement(ref service._waiting);
        }
    }

    /// <summary>Grava o registro e, no cartão da raiz, os números já usados (o que não pode se perder com ele).</summary>
    private void Persist(MultiverseRegistry registry)
    {
        if (_gathering || _behindWorld)
        {
            _gathered = registry;
            return;
        }
        _library.Mark(registry.RootId, registry.NextFork - 1, registry.NextEvent - 1);
        _store.Save(registry);
    }

    private (WorldState World, long Tick, IReadOnlyList<SavedTraveler> Travelers)? _asSaved; // #985: quem de fora estava vivo no instante que se grava
    private (WeakReference<WorldState> World, long Ms)? _mourned; // sem segurar o mundo: a última virada em que se olhou quem de fora vivia: um save que acaba depois dela conta um instante mais velho
    private bool _gathering; // o que o save do dia solta (OnSaved) muda o registro várias vezes: ele se grava uma, no fim. Só com o portão
    private bool _behindWorld; // um parado se grava fora do portão, e o registro já sabe do dia dele: ninguém o grava antes (KeepAside). Só com o portão
    private MultiverseRegistry? _gathered;

    private void Flush()
    {
        if (_gathered is not { } registry || _gathering || _behindWorld) return;
        _gathered = null;
        Persist(registry);
    }

    /// <summary>Grava um parado que mudou, sem o portão (com mil pessoas são 0,1 a 0,4 s, e o mundo aberto anda enquanto isso), e só depois o registro. Quem chama já pôs
    /// <see cref="_behindWorld"/>, no mesmo portão em que mudou o registro.</summary>
    private void KeepAside(Place place, Action? then = null)
    {
        try { place.Save(); }
        finally
        {
            lock (_library.Gate)
            {
                _behindWorld = false;
                Flush();
            }
        }
        lock (_library.Gate)
        {
            Persist(place.Registry);
            then?.Invoke();
        }
    }

    /// <summary>O registro do multiverso do mundo aberto, com o relógio acertado; nulo com o bloco desligado.</summary>
    public MultiverseRegistry? Registry()
    {
        lock (_library.Gate) return Sync(_library.CurrentId, _host.Current);
    }

    /// <param name="turning">A virada do dia, que acerta o relógio sempre. Fora dela ele espera a fatia em curso: o que o parado vive não pode depender de quem olhou o registro
    /// no meio, nem da hora do save de que uma fatia interrompida vai ser retomada.</param>
    private MultiverseRegistry? Sync(Guid id, WorldState world, bool turning = false)
    {
        if (world.Multiverse is null) return null;
        var registry = _store.Of(id) ?? Rebuild(id, world);
        if (turning || (!Slicing && (registry.Slices is null || registry.ActiveId != id))) registry.Sync(id, world.CurrentDate.TotalMilliseconds);
        registry.Rename(id, world.Name);
        registry.Describe(id, world);
        if (Guardians.Of(world) is { } drawn) Guardians.Adopt(world, registry.UseGuardian(drawn)); // #1174: um por jogo, o mesmo em todos os universos dele
        Prune(registry, keep: id);
        return registry;
    }

    /// <summary>Primeira vez (ou arquivo perdido): a raiz e as linhas que o catálogo de saves conhece no mesmo arquivo.</summary>
    private MultiverseRegistry Rebuild(Guid id, WorldState world)
    {
        var rootId = _library.Info(id)?.Line?.FileId ?? id;
        var used = _library.Info(rootId)?.Universe ?? new SavedUniverse();
        long branches = _library.List().Where(w => w.Line?.FileId == rootId).Select(w => (long)w.Line!.Branch).DefaultIfEmpty(0).Max();
        var registry = _store.Create(rootId, Math.Max(used.Forks, branches) + 1, used.Events + 1);
        ulong origin = world.Multiverse!.Lineage?.OriginSeed ?? world.Seed;
        foreach (var info in _library.List().Where(w => w.WorldId == rootId || w.Line?.FileId == rootId).OrderBy(w => w.Line?.Branch ?? 0))
            registry.Add(info.WorldId, info.Line?.ParentId, info.Line is null ? UniverseKind.Foreign : UniverseKind.Branch, info.Name, info.Seed, origin,
                (info.Line?.DivergeTick ?? 0) * WorldMillis.PerHour, info.CurrentDate * WorldMillis.PerHour);
        foreach (var line in registry.Universes) registry.Describe(line.Id, world); // todas da mesma origem: o mesmo céu, os mesmos pacotes
        if (registry.Find(id) is null)
            registry.Add(id, null, UniverseKind.Foreign, world.Name, world.Seed, origin, 0, world.CurrentDate.TotalMilliseconds);
        return registry;
    }

    private void OnSaved(Guid id, WorldState world)
    {
        if (_gathering) // dentro de outra: ela grava
        {
            Told(id, world);
            return;
        }
        _gathering = true;
        try { Told(id, world); }
        finally
        {
            _gathering = false;
            Flush();
        }
    }

    private void Told(Guid id, WorldState world)
    {
        var then = _asSaved is { } saved && ReferenceEquals(saved.World, world) && saved.Tick == _library.Info(id)?.CurrentDate ? saved.Travelers : TravelersOf(world);
        _asSaved = null;
        if (_turn is { } turn && ReferenceEquals(turn.World, world))
        {
            _turn = null;
            _saveTookMs = Math.Max(Time.GetElapsedTime(turn.Began).TotalMilliseconds, _saveTookMs * 0.8);
            turn.Then();
        }
        if (id == _library.CurrentId) Restored(id); // o que estava pronto para abrir abriu
        if (id != _library.CurrentId) return; // o último dia de quem acabou, codificado ao lado: o aberto já é outro
        if (Sync(id, world) is not { } registry) return;
        registry.Incursions?.Saved(id, world.Multiverse!, _library.Info(id)!.CurrentDate * WorldMillis.PerHour, DayMs(world)); // o save do dia corre ao lado: o mundo pode já estar adiante dele
        bool old = _mourned is { } seen && seen.World.TryGetTarget(out var turned) && ReferenceEquals(turned, world) && then.Any(t => t.AtMs < seen.Ms);
        if (!Slicing && !old) Mourn(registry, id, then); // quem sai desta linha já sabe quem ficou nela
        Persist(registry);
    }

    /// <summary>Um mundo foi apagado, pelo menu ou por aqui: some do registro e fica a notícia no diário. A raiz leva o registro inteiro.</summary>
    private void OnDeleted(Guid id)
    {
        if (_store.Of(id) is not { } registry) return;
        if (registry.RootId == id)
        {
            _store.Drop(registry);
            return;
        }
        Collapsed(registry, registry.Find(id)!);
        Persist(registry);
    }

    private static void Collapsed(MultiverseRegistry registry, UniverseRecord gone)
    {
        registry.Append("collapsed", gone.ParentId is { } parent ? [parent, gone.Id] : [gone.Id], gone.Name);
        registry.Remove(gone.Id);
    }

    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    /// <summary>Por que não cabe mais um universo; nulo = cabe. Nada é apagado para abrir lugar.</summary>
    private string? Full(MultiverseRegistry registry, MultiverseRules rules)
    {
        if (registry.Universes.Count >= rules.MaxUniverses)
            return $"Multiverse.MaxUniverses: já há {registry.Universes.Count} universos guardados, o teto deste mundo. Apague um para abrir outro.";
        long used = registry.Universes.Where(u => u.Id != registry.RootId).Sum(u => _library.BytesOf(u.Id));
        return used < (long)rules.MaxMegabytes << 20 ? null
            : $"Multiverse.MaxMegabytes: os universos guardados já ocupam {used >> 20} MB, o teto é {rules.MaxMegabytes} MB. Apague um para abrir outro.";
    }

    /// <summary>Apaga, a pedido, todas as linhas soltas (<see cref="MultiverseRegistry.IsLoose"/>), da mais esquecida à mais recente. A mãe não é
    /// tocada: some o ramo, fica a notícia no diário. Devolve as apagadas.</summary>
    public Outcome<CollectResponse> Collect()
    {
        Quiet();
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<CollectResponse>.Refuse(409, OffError);
            if (_library.Moving?.Invoke() is { } busy) return Outcome<CollectResponse>.Refuse(409, busy);
            var gone = new List<Guid>();
            for (bool again = true; again;) // coletar a neta pode soltar a filha
            {
                again = false;
                foreach (var loose in registry.Collectable(_host.Current.Multiverse!.Rules, DayMs(_host.Current)))
                    if (Discard(registry, loose))
                    {
                        gone.Add(loose.Id);
                        again = true;
                    }
            }
            Persist(registry);
            return new CollectResponse(gone);
        }
    }

    /// <summary>Apaga, a pedido, um universo que nada segura (o próprio, de outra seed, só se segura por ser raiz de si). Com
    /// <paramref name="evenPinned"/>, a marca de fixado também não o segura; se outra coisa o segura, a marca fica.</summary>
    public Outcome<UniverseView> Remove(Guid id, bool evenPinned = false)
    {
        Quiet();
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<UniverseView>.Refuse(409, OffError);
            if (_library.Moving?.Invoke() is { } busy) return Outcome<UniverseView>.Refuse(409, busy);
            if (registry.Find(id) is not { } record) return Outcome<UniverseView>.Refuse(404, "universo desconhecido");
            if (id == registry.RootId) return Outcome<UniverseView>.Refuse(409, "a raiz se apaga pelo menu de mundos, com todas as linhas dela");
            var view = View(registry, record);
            bool unpin = evenPinned && record.Pinned;
            if (unpin) registry.Pin(id, false);
            try
            {
                if (HeldBy(id) is { } held) return Outcome<UniverseView>.Refuse(409, held);
                if (!Discard(registry, record)) return Outcome<UniverseView>.Refuse(409, "este universo está em uso");
            }
            finally
            {
                if (unpin) registry.Pin(id, true); // recusado ou com erro no disco, continua protegido; apagado, já não está no registro
            }
            Persist(registry);
            return view;
        }
    }

    /// <summary>O que impede apagar <paramref name="id"/>, por qualquer caminho; nulo = nada. A raiz leva com ela todas as linhas do arquivo e o
    /// registro: segura-a quem tem a casa, o destino ou a partida num universo que fica (perderia a casa, ou a volta).</summary>
    private string? HeldBy(Guid id)
    {
        if (_store.Of(id) is not { } registry) return null;
        Prune(registry, keep: _library.CurrentId);
        if (registry.Find(id) is not { } record) return null;
        if (id != registry.RootId)
        {
            var held = registry.AnchorsOf(record).Where(a => a != UniverseAnchor.Root && (a != UniverseAnchor.Active || id == _library.CurrentId)).Select(Name).ToArray();
            return held.Length > 0 ? $"este universo está seguro por: {string.Join(", ", held)}" : null;
        }
        bool Goes(Guid? universe) => universe == id || universe is { } u && _library.Info(u)?.Line?.FileId == id;
        return registry.Crossings.Any(c =>
        {
            bool[] ends = [Goes(c.Home), Goes(c.To), c.Waiting is { } w ? Goes(WorldIdentity.WorldIdFor(w.FromSeed)) : Goes(c.To)];
            return ends.Any(e => !e);
        }) ? $"este universo está seguro por: {Name(UniverseAnchor.Traveler)}" : null;
    }

    private void Prune(MultiverseRegistry registry, Guid keep)
    {
        foreach (var gone in registry.Universes.Where(u => _library.Info(u.Id) is null && u.Id != keep).ToArray()) registry.Remove(gone.Id); // apagado pelo menu
    }

    private bool Discard(MultiverseRegistry registry, UniverseRecord gone)
    {
        if (_library.Delete(gone.Id) is not (204 or 404)) return false;
        if (registry.Find(gone.Id) is not null) Collapsed(registry, gone); // o save já não existia: ninguém avisou
        return true;
    }

    private static string Name(UniverseAnchor anchor) => char.ToLowerInvariant(anchor.ToString()[0]) + anchor.ToString()[1..];

    public IReadOnlyList<UniverseView> Universes()
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (Registry() is not { } registry)
            {
                long now = world.CurrentDate.TotalMilliseconds;
                return [new UniverseView(_library.CurrentId, null, "foreign", world.Name, 0, now, now, Text(world.Seed), [.. (world.Packs ?? []).Select(p => p.Id)], 1, 1, [0, 0, 0], true, ["root", "active"], 0, false, world.Cosmos?.UniverseId)];
            }
            return [.. registry.Universes.OrderBy(u => u.Id != registry.RootId).ThenBy(u => u.DivergeMs).ThenBy(u => u.Id).Select(u => View(registry, u))];
        }
    }

    private UniverseView View(MultiverseRegistry registry, UniverseRecord u)
    {
        var anchors = registry.AnchorsOf(u);
        return new UniverseView(u.Id, u.ParentId, MultiverseStore.KindOf(u), u.Name, u.DivergeMs, registry.NowMs(u), u.SimulatedToMs, Text(u.Seed), u.PackIds,
            anchors.Count, Math.Round(registry.Stability(u, _host.Current.Multiverse!.Rules, DayMs(_host.Current)), 4), registry.PositionOf(u),
            u.Id == registry.ActiveId, [.. anchors.Select(Name)], _library.BytesOf(u.Id),
            registry.IsLoose(u, _host.Current.Multiverse!.Rules, DayMs(_host.Current)), u.CosmosId,
            u.Ended is { } end ? new UniverseEndView(end.AtMs, end.IncursionId, end.Outcome, end.Population, end.Refugees, end.Dead, end.Coin, end.Goods) : null);
    }

    /// <summary>A seed em texto: 64 bits não cabem no número de um cliente JSON.</summary>
    private static string Text(ulong seed) => seed.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A linha do tempo de um universo (o aberto, sem id): instantes a que dá para voltar, ramos, os <paramref name="limit"/>
    /// fatos mais pesados em ordem de data e o que atravessou. Universo parado é lido do disco sem ser montado.
    /// Com <paramref name="playerId"/>, só os fatos de quem o personagem conhece, os que a cidade dele conta e os que não são de ninguém (#1167).</summary>
    public TimelineView? Timeline(Guid? universeId, int limit, string? playerId = null)
    {
        Dictionary<long, (string Name, WorldDate Birth)>? known = null;
        EventPerson[] people = [];
        HashSet<Guid>? lines = null;
        (ulong HomeSeed, NpcId Home, ulong? SplitAt) self = default;
        // de gente, só de quem ele conhece; de uma cidade inteira (#827), só o que a cidade dele conta; o que não é de ninguém nem de lugar nenhum, todos veem
        bool Tells(Fact f, Func<long, bool> knows, IReadOnlySet<FactId> told) =>
            known is null || (f.Participants.Count > 0 ? f.Participants.Any(p => knows(p.Value)) : f.Location is null || told.Contains(f.Id));
        bool Reads(Guid line) => lines?.Contains(line) != false;
        TimelineView view;
        Npc? me = null;
        ulong seed;
        bool sprung;
        SnapshotBlocks? blocks = null;
        IReadOnlyList<Fact> facts = [];
        Dictionary<long, string> names = [];
        lock (_library.Gate)
        {
            var world = _host.Current;
            var id = universeId ?? _library.CurrentId;
            var registry = Registry();
            var record = registry?.Find(id);
            bool open = id == _library.CurrentId;
            if (record is null && !open) return null;
            if (playerId is not null)
            {
                known = KnownTo(playerId);
                people = [.. known.Select(p => PersonOf(world, new NpcId(p.Key), p.Value.Birth))];
                me = VoyagerOf(playerId) is { } voyager ? world.FindNpc(voyager.Npc) : null;
                if (me is not null) self = world.Multiverse?.LinkOf(me.Id) is { } link ? (link.HomeSeed, link.Home, link.SplitAt) : (world.Seed, me.Id, null);
                lines = [_library.CurrentId, .. (KnownLines(playerId) ?? []).Select(l => l.Id)];
                if (!Reads(id)) return null; // a que ele não conhece, para ele não existe
            }
            sprung = record?.ParentId is not null;
            seed = record?.Seed ?? world.Seed;
            long now = record is null ? world.CurrentDate.TotalMilliseconds : registry!.NowMs(record);
            if (open)
            {
                var told = (me is null ? null : world.FindCity(me.City))?.CanonSlots.Select(s => s.OriginFactId).ToHashSet() ?? [];
                facts = [.. Notable(world.Facts.Where(f => world.HistoryIndex.Reads(f.Id) && Tells(f, id => known!.ContainsKey(id), told)), limit)];
                foreach (var who in facts.SelectMany(f => f.Participants))
                    if (world.FindNpc(who) is { } npc) names[who.Value] = npc.Name;
            }
            else blocks = _library.ReadBlocks(id);
            var instants = _library.Instants(id);
            _library.CloseIdleFiles();
            view = new TimelineView(id, record?.ParentId is { } parent && Reads(parent) ? parent : null, record?.Name ?? world.Name, record?.DivergeMs ?? 0, now, record?.SimulatedToMs ?? now,
                [.. instants.Select(i => new TimelineInstant(i.Tick * WorldMillis.PerHour, i.Owner))],
                [.. (registry?.Universes ?? []).Where(u => u.ParentId == id && Reads(u.Id)).OrderBy(u => u.DivergeMs).ThenBy(u => u.Id).Select(u => new TimelineBranch(u.Id, u.DivergeMs))],
                [],
                [.. (registry?.Journal ?? []).Where(e => e.Universes.Contains(id) && (known is null || Heard(e))).Select(e =>
                    new TimelineEvent(e.Id, e.Kind, e.AtMs[e.Universes.ToList().IndexOf(id)], e.Universes, LineNames.Modern(e.Payload), e.CauseId))]);
        }
        if (blocks is not null) // fora do portão: abrir o bloco é o que demora
        {
            var past = _pasts.Of(blocks);
            var there = past.BodyOf(self, seed); // o corpo dele lá tem outro número
            var told = past.ToldTo(there);
            facts = [.. past.Facts.Where(f => Tells(f, Knows, told))];

            // depois da separação o mesmo id pode ser de outra pessoa
            bool Knows(long id) => id == there?.Value || known!.TryGetValue(id, out var person) && past.People.TryGetValue(id, out var same) && LineDigest.Same(person, same);
        }
        return view with
        {
            Facts = [.. Notable(facts, limit).Select(f => new TimelineFact(f.Id.Value, f.Tick * WorldMillis.PerHour, f.Kind.ToString(),
                LivingEventPresentationCatalog.Describe(f), Math.Round(f.Significance, 4), [.. f.Participants.Select(p => p.Value)],
                sprung && f.Tick * WorldMillis.PerHour <= view.DivergeMs,
                [.. f.Participants.Where(p => names.ContainsKey(p.Value)).Select(p => names[p.Value])]))],
        };

        // de quem passou de uma linha a outra, só o que ele sabe: entre linhas que conhece e, se há um nome, de quem conhece; quem só olhou não deixa rastro
        bool Heard(MultiversalEvent e) => e.Universes.All(Reads) && e.Kind switch
        {
            "crossed" or StayedEvent => e.Who is { } who ? people.Any(p => p.Same(who))
                : known!.Values.Any(p => p.Name == e.Payload), // gravado antes de o evento dizer quem é
            "entered" => false,
            _ => true,
        };
    }

    private static IEnumerable<Fact> Notable(IEnumerable<Fact> facts, int limit) =>
        facts.OrderByDescending(f => f.Significance).ThenByDescending(f => f.Tick).ThenBy(f => f.Id.Value).Take(limit).OrderBy(f => f.Tick).ThenBy(f => f.Id.Value);

    public Outcome<UniverseView> Pin(Guid id, bool pinned)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<UniverseView>.Refuse(409, OffError);
            if (registry.Find(id) is null) return Outcome<UniverseView>.Refuse(404, "universo desconhecido");
            registry.Pin(id, pinned);
            Persist(registry);
            return View(registry, registry.Find(id)!);
        }
    }

    /// <summary>Cria um universo de seed própria (outro período, outros packs), guardado sem abrir. Nasce na hora do cenário dele.</summary>
    public Outcome<UniverseView> CreateForeign(CreateUniverseRequest request)
    {
        var packed = _packs.Apply(request.ScenarioJson ?? "", request.PackIds); // #106: sem pacote, o texto do pedido sem tocar
        if (!packed.IsSuccess) return Outcome<UniverseView>.Refuse(400, packed.Error!);
        string periodId = request.PeriodId?.Trim() ?? "";
        var loaded = _packs.Guard(packed.Value!, () => ScenarioLoaderV2.LoadWorld(packed.Value!.Json, names: _names.OwnOf(periodId)));
        if (!loaded.IsSuccess) return Outcome<UniverseView>.Refuse(400, loaded.Error!);
        var world = loaded.Value.World;
        Quiet();
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<UniverseView>.Refuse(409, OffError);
            if (world.Multiverse is null) world.UseMultiverse(_host.Current.Multiverse!.Rules with { Words = null }); // de dentro dele também se volta; o que os números dele querem dizer, só ele diria
            if (_library.Contains(world.Seed)) return Outcome<UniverseView>.Refuse(409, "Já existe um universo com esta seed.");
            if (Full(registry, _host.Current.Multiverse!.Rules) is { } full) return Outcome<UniverseView>.Refuse(409, full);
            if (registry.Guardian is { } guardian) Guardians.Adopt(world, guardian);
            world.Rename(UniqueName(string.IsNullOrWhiteSpace(request.Name) ? $"Universo {registry.Universes.Count + 1}" : request.Name.Trim()));
            world.AssignPeriod(periodId);
            world.AssignPacks(packed.Value!.Packs);
            _library.AddDormant(world);
            _library.CloseIdleFiles();
            var id = WorldIdentity.WorldIdFor(world.Seed);
            registry.Add(id, null, UniverseKind.Foreign, world.Name, world.Seed, world.Seed, 0, world.CurrentDate.TotalMilliseconds);
            registry.Describe(id, world);
            registry.Append("created", [id], world.Name);
            Persist(registry);
            return View(registry, registry.Find(id)!);
        }
    }

    private string UniqueName(string name)
    {
        name = name.Length <= 34 ? name : name[..34];
        var taken = _library.List().Select(w => w.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string candidate = name;
        for (int n = 2; taken.Contains(candidate); n++) candidate = $"{name} ({n})";
        return candidate;
    }
}
