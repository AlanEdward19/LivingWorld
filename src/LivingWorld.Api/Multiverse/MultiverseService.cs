using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Multiverse;

/// <summary>O multiverso do hospedeiro (#690, ADR-0068): junta o registro (fichas e relógio), a biblioteca (o que está em disco) e o
/// mundo aberto. Só um universo roda por vez; os outros são ficha até alguém entrar. Tudo sob o <c>Gate</c> da biblioteca, o mesmo do
/// laço do mundo; a simulação sob demanda roda fora dele, num mundo à parte.</summary>
public sealed partial class MultiverseService
{
    public const string OffError = "Multiverse: este mundo não liga o bloco no cenário";
    private readonly WorldHost _host;
    private readonly SavedWorldLibrary _library;
    private readonly SimulationHost _simulation;
    private readonly PlayerCommandGateway _players;
    private readonly Func<WorldState, WorldClock> _clockFor;
    private readonly MultiverseStore _store;

    public MultiverseService(WorldHost host, SavedWorldLibrary library, SimulationHost simulation, PlayerCommandGateway players, Func<WorldState, WorldClock> clockFor)
    {
        (_host, _library, _simulation, _players, _clockFor) = (host, library, simulation, players, clockFor);
        _store = new MultiverseStore(library.WorldsDirectory);
        library.Saved = OnSaved;
        lock (library.Gate) // o processo pode ter caído no meio de uma travessia
            if (Registry() is { } registry && Recover(registry, host.Current)) library.Save(host.Current);
    }

    /// <summary>O registro do multiverso do mundo aberto, com o relógio acertado; nulo com o bloco desligado.</summary>
    public MultiverseRegistry? Registry()
    {
        lock (_library.Gate) return Sync(_library.CurrentId, _host.Current);
    }

    private MultiverseRegistry? Sync(Guid id, WorldState world)
    {
        if (world.Multiverse is null) return null;
        var registry = _store.Of(id) ?? Rebuild(id, world);
        registry.Sync(id, world.CurrentDate.TotalMilliseconds);
        registry.Rename(id, world.Name);
        foreach (var gone in registry.Universes.Where(u => _library.Info(u.Id) is null && u.Id != id).ToArray()) registry.Remove(gone.Id); // apagado pelo menu
        return registry;
    }

    /// <summary>Primeira vez (ou arquivo perdido): a raiz e as linhas que o catálogo de saves conhece no mesmo arquivo.</summary>
    private MultiverseRegistry Rebuild(Guid id, WorldState world)
    {
        var rootId = _library.Info(id)?.Line?.FileId ?? id;
        var registry = _store.Create(rootId);
        ulong origin = world.Multiverse!.Lineage?.OriginSeed ?? world.Seed;
        foreach (var info in _library.List().Where(w => w.WorldId == rootId || w.Line?.FileId == rootId).OrderBy(w => w.Line?.Branch ?? 0))
            registry.Add(info.WorldId, info.Line?.ParentId, info.Line is null ? UniverseKind.Foreign : UniverseKind.Branch, info.Name, info.Seed, origin,
                (info.Line?.DivergeTick ?? 0) * WorldMillis.PerHour, info.CurrentDate * WorldMillis.PerHour);
        if (registry.Find(id) is null)
            registry.Add(id, null, UniverseKind.Foreign, world.Name, world.Seed, origin, 0, world.CurrentDate.TotalMilliseconds);
        return registry;
    }

    private void OnSaved(Guid id, WorldState world)
    {
        if (Sync(id, world) is not { } registry || _moving) return;
        Attend(registry, id, world);
        Collect(registry, world.Multiverse!.Rules, DayMs(world));
        _store.Save(registry);
    }

    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    /// <summary>Fecha as linhas que ninguém segura há mais que o prazo. A mãe não é tocada: some o ramo, fica a notícia no diário.</summary>
    private void Collect(MultiverseRegistry registry, MultiverseRules rules, long dayMs)
    {
        if (_job is { Done: false }) return;
        for (bool again = true; again;) // coletar a neta pode soltar a filha
        {
            again = false;
            foreach (var gone in registry.Collectable(rules, dayMs)) again |= Discard(registry, gone);
        }
    }

    private bool Discard(MultiverseRegistry registry, UniverseRecord gone)
    {
        if (_library.Delete(gone.Id) is not (204 or 404)) return false;
        Guid[] told = gone.ParentId is { } parent ? [parent, gone.Id] : [gone.Id];
        registry.Append("collapsed", told, gone.Name);
        registry.Remove(gone.Id);
        return true;
    }

    public IReadOnlyList<UniverseView> Universes()
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (Registry() is not { } registry)
            {
                long now = world.CurrentDate.TotalMilliseconds;
                return [new UniverseView(_library.CurrentId, null, "foreign", world.Name, 0, now, now, world.Seed, [], 1, 1, [0, 0, 0], true, ["root", "active"])];
            }
            return [.. registry.Universes.OrderBy(u => u.Id != registry.RootId).ThenBy(u => u.DivergeMs).ThenBy(u => u.Id).Select(u => View(registry, u))];
        }
    }

    private UniverseView View(MultiverseRegistry registry, UniverseRecord u)
    {
        var anchors = registry.AnchorsOf(u);
        return new UniverseView(u.Id, u.ParentId, MultiverseStore.KindOf(u), u.Name, u.DivergeMs, registry.NowMs(u), u.SimulatedToMs, u.Seed, u.PackIds,
            anchors.Count, Math.Round(registry.Stability(u, _host.Current.Multiverse!.Rules, DayMs(_host.Current)), 4), registry.PositionOf(u),
            u.Id == registry.ActiveId, [.. anchors.Select(a => char.ToLowerInvariant(a.ToString()[0]) + a.ToString()[1..])]);
    }

    /// <summary>A linha do tempo de um universo (o aberto, sem id): instantes a que dá para voltar, ramos, os <paramref name="limit"/>
    /// fatos mais pesados em ordem de data e o que atravessou. Universo parado é lido do disco sem ser montado.</summary>
    public TimelineView? Timeline(Guid? universeId, int limit)
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            var id = universeId ?? _library.CurrentId;
            var registry = Registry();
            var record = registry?.Find(id);
            bool open = id == _library.CurrentId;
            if (record is null && !open) return null;
            long now = record is null ? world.CurrentDate.TotalMilliseconds : registry!.NowMs(record);
            long diverge = record?.DivergeMs ?? 0;
            var facts = open ? world.Facts : _library.FactsOf(id);
            var instants = _library.Instants(id);
            _library.CloseIdleFiles();
            return new TimelineView(id, record?.ParentId, record?.Name ?? world.Name, diverge, now, record?.SimulatedToMs ?? now,
                [.. instants.Select(i => new TimelineInstant(i.Tick * WorldMillis.PerHour, i.Owner))],
                [.. (registry?.Universes ?? []).Where(u => u.ParentId == id).OrderBy(u => u.DivergeMs).ThenBy(u => u.Id).Select(u => new TimelineBranch(u.Id, u.DivergeMs))],
                [.. Notable(facts, limit).Select(f => new TimelineFact(f.Id.Value, f.Tick * WorldMillis.PerHour, f.Kind.ToString(),
                    LivingEventPresentationCatalog.Describe(f.Kind), Math.Round(f.Significance, 4), [.. f.Participants.Select(p => p.Value)],
                    record?.ParentId is not null && f.Tick * WorldMillis.PerHour <= diverge))],
                [.. (registry?.Journal ?? []).Where(e => e.Universes.Contains(id)).Select(e =>
                    new TimelineEvent(e.Id, e.Kind, e.AtMs[e.Universes.ToList().IndexOf(id)], e.Universes, e.Payload, e.CauseId))]);
        }
    }

    private static IEnumerable<Fact> Notable(IReadOnlyList<Fact> facts, int limit) =>
        facts.OrderByDescending(f => f.Significance).ThenByDescending(f => f.Tick).ThenBy(f => f.Id.Value).Take(limit).OrderBy(f => f.Tick).ThenBy(f => f.Id.Value);

    public Outcome<UniverseView> Pin(Guid id, bool pinned)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<UniverseView>.Refuse(409, OffError);
            if (registry.Find(id) is null) return Outcome<UniverseView>.Refuse(404, "universo desconhecido");
            registry.Pin(id, pinned);
            _store.Save(registry);
            return View(registry, registry.Find(id)!);
        }
    }

    /// <summary>Cria um universo de seed própria (outro período, outros packs), guardado sem abrir. Nasce na hora do cenário dele.</summary>
    public Outcome<UniverseView> CreateForeign(CreateUniverseRequest request)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(request.ScenarioJson ?? "");
        if (!loaded.IsSuccess) return Outcome<UniverseView>.Refuse(400, loaded.Error!);
        var world = loaded.Value.World;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<UniverseView>.Refuse(409, OffError);
            if (world.Multiverse is null) world.UseMultiverse(_host.Current.Multiverse!.Rules); // de dentro dele também se volta
            if (_library.Contains(world.Seed)) return Outcome<UniverseView>.Refuse(409, "Já existe um universo com esta seed.");
            if (!MakeRoom(registry)) return Outcome<UniverseView>.Refuse(409, "Multiverse.MaxUniverses: teto cheio e todos ancorados");
            world.Rename(UniqueName(string.IsNullOrWhiteSpace(request.Name) ? $"Universo {registry.Universes.Count + 1}" : request.Name.Trim()));
            world.AssignPeriod(request.PeriodId?.Trim() ?? "");
            _library.AddDormant(world);
            _library.CloseIdleFiles();
            var id = WorldIdentity.WorldIdFor(world.Seed);
            registry.Add(id, null, UniverseKind.Foreign, world.Name, world.Seed, world.Seed, 0, world.CurrentDate.TotalMilliseconds, request.PackIds);
            registry.Append("created", [id], world.Name);
            _store.Save(registry);
            return View(registry, registry.Find(id)!);
        }
    }

    private bool MakeRoom(MultiverseRegistry registry)
    {
        int max = _host.Current.Multiverse!.Rules.MaxUniverses;
        while (registry.Universes.Count >= max)
            if (registry.OldestUnanchored() is not { } oldest || !Discard(registry, oldest)) return false;
        return true;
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
