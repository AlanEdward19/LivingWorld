using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse.Incursions;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Viagem em aberto, vista de fora: alguém de <paramref name="Home"/> está em <paramref name="To"/>. As duas pontas ficam
/// ancoradas até a volta (ou a morte dele). Com <paramref name="Waiting"/>, ele ainda está no caminho: o destino está parado, e ele
/// chega quando a história de lá passar por <paramref name="ArrivesAtMs"/>. <paramref name="Seat"/>: ele foge de um universo que acabou, e chega com a leva dele.</summary>
public sealed record OpenCrossing(string Id, Guid Home, NpcId Person, Guid To,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(CapsuleOnce))] TravelerCapsule? Waiting = null, long ArrivesAtMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FlightSeat? Seat = null);

/// <summary>O lugar de alguém numa fuga (#691): de que incursão, em que leva e com que família.</summary>
public sealed record FlightSeat(string Incursion, int Wave, int Family);

/// <summary>Quem é de <paramref name="Home"/> e morreu em <paramref name="In"/>: em casa ninguém sabe (consta como sumido), mas o jogador dele sabe.
/// Com <paramref name="SplitAt"/>, é a cópia que uma linha fez dele, e não ele.</summary>
public sealed record LostTraveler(Guid Home, NpcId Person, Guid In, string InName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null);

/// <summary>Até que data um universo parado vive na fatia de hoje (#691).</summary>
public sealed record UniverseSlice(Guid Universe, long ToMs);

/// <summary>O registro de universos de um multiverso (ADR-0068): fichas, relógio comum, âncoras, coleta e o diário do que atravessa.
/// Lógica pura, sem disco nem relógio de máquina; quem hospeda guarda o JSON. Universo parado é só a ficha: nada aqui percorre
/// mundo.</summary>
public sealed class MultiverseRegistry
{
    /// <summary>Entradas guardadas no diário; as mais antigas saem primeiro.</summary>
    public const int JournalCap = 2000;

    private readonly SortedDictionary<Guid, UniverseRecord> _universes = [];
    private readonly List<MultiversalEvent> _journal;
    private readonly List<OpenCrossing> _crossings;
    private readonly List<LostTraveler> _lost;

    public MultiverseRegistry(Guid rootId, Guid activeId, long elapsedMs = 0, long nextFork = 1, long nextEvent = 1,
        IReadOnlyList<UniverseRecord>? universes = null, IReadOnlyList<MultiversalEvent>? journal = null, IReadOnlyList<OpenCrossing>? crossings = null,
        IncursionBook? incursions = null,
        IReadOnlyList<LostTraveler>? lost = null,
        IReadOnlyList<UniverseSlice>? slices = null,
        Guardian? guardian = null)
    {
        RootId = rootId;
        ActiveId = activeId;
        ElapsedMs = elapsedMs;
        NextFork = nextFork;
        NextEvent = nextEvent;
        foreach (var record in universes ?? []) _universes[record.Id] = record;
        _journal = [.. journal ?? []];
        _crossings = [.. crossings ?? []];
        Incursions = incursions;
        _lost = [.. lost ?? []];
        Slices = slices;
        Guardian = guardian;
    }

    public Guid RootId { get; }
    public Guid ActiveId { get; private set; }
    /// <summary>Tempo decorrido do multiverso (ms): anda junto com o universo aberto, qualquer que ele seja.</summary>
    public long ElapsedMs { get; private set; }
    public long NextFork { get; private set; }
    public long NextEvent { get; private set; }
    public IReadOnlyList<UniverseRecord> Universes => [.. _universes.Values];
    public IReadOnlyList<MultiversalEvent> Journal => _journal;
    public IReadOnlyList<OpenCrossing> Crossings => _crossings;
    /// <summary>As colisões entre universos (#691); nulo enquanto nenhum mundo daqui as liga.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IncursionBook? Incursions { get; private set; }

    /// <summary>Quem zela por este jogo (#1174): o primeiro universo aberto o sorteia, e vale para todos. Nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guardian? Guardian { get; private set; }

    public Guardian UseGuardian(Guardian drawn) => Guardian ??= drawn;

    public IncursionBook UseIncursions() => Incursions ??= new IncursionBook(wornToEvent: 0, healedToMs: ElapsedMs);
    public IReadOnlyList<LostTraveler> Lost => _lost;

    /// <summary>A fatia que hoje ainda está sendo vivida; nulo sem nenhuma. Fica gravada para que uma queda no meio dela não mude a história: ao reabrir, ela é vivida até aqui.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<UniverseSlice>? Slices { get; private set; }

    public void Slicing(IReadOnlyList<UniverseSlice>? slices) => Slices = slices;

    public UniverseRecord? Find(Guid id) => _universes.GetValueOrDefault(id);

    /// <summary>Que data é agora no universo (vivida ou não).</summary>
    public long NowMs(UniverseRecord universe) => universe.Ended?.AtMs ?? ElapsedMs + universe.OffsetMs;

    /// <summary>O universo acabou: a data dele para, o save fica. Quem era de lá e está fora não tem mais para onde voltar.</summary>
    public void End(Guid id, UniverseEnd end)
    {
        Change(id, r => r with { Ended = end });
        _crossings.RemoveAll(c => c.Waiting is null && (c.Home == id || c.To == id));
    }

    /// <summary>Que data é em <paramref name="to"/> quando em <paramref name="from"/> é <paramref name="fromMs"/>. Um universo parado é vivido depois:
    /// o que acontece nele tem a hora dele, não a de agora.</summary>
    public static long Across(UniverseRecord from, long fromMs, UniverseRecord to) => fromMs - from.OffsetMs + to.OffsetMs;

    /// <summary>O que falta viver até agora.</summary>
    public long DebtMs(UniverseRecord universe) => Math.Max(0, NowMs(universe) - universe.SimulatedToMs);

    public UniverseRecord Add(Guid id, Guid? parentId, UniverseKind kind, string name, ulong seed, ulong originSeed, long divergeMs, long simulatedToMs,
        IReadOnlyList<string>? packIds = null)
    {
        var record = new UniverseRecord(id, parentId, kind, name, seed, originSeed, divergeMs, simulatedToMs - ElapsedMs, simulatedToMs, ElapsedMs, packIds ?? []);
        return _universes[id] = record;
    }

    public long TakeForkNumber() => NextFork++;

    /// <summary>O universo aberto está em <paramref name="worldMs"/>: o tempo comum anda com ele. Se ele aparece antes do que o relógio
    /// dizia (um save aberto direto, sem viver a dívida), é a data dele que se reacerta; o tempo comum nunca volta.</summary>
    public void Sync(Guid active, long worldMs)
    {
        if (!_universes.TryGetValue(active, out var record)) return;
        ActiveId = active;
        long elapsed = worldMs - record.OffsetMs;
        if (elapsed >= ElapsedMs) ElapsedMs = elapsed;
        else record = record with { OffsetMs = worldMs - ElapsedMs };
        _universes[active] = record with { SimulatedToMs = worldMs, LastVisitMs = ElapsedMs };
    }

    /// <summary>Um universo parado viveu até <paramref name="worldMs"/> (simulação sob demanda).</summary>
    public void Simulated(Guid id, long worldMs) => Change(id, r => r with { SimulatedToMs = Math.Max(r.SimulatedToMs, worldMs) });

    public void Rename(Guid id, string name) => Change(id, r => r with { Name = name });
    /// <summary>O que a ficha diz do mundo sem abri-lo: o universo físico em volta e os pacotes de que ele nasceu.</summary>
    public void Describe(Guid id, WorldState world) =>
        Change(id, r => r with { CosmosId = world.Cosmos?.UniverseId, PackIds = [.. (world.Packs ?? []).Select(p => p.Id)] });
    public void Rewrote(Guid id, FactRewrite rewrite) => Change(id, r => r with { Rewrite = rewrite });
    public void Pin(Guid id, bool pinned) => Change(id, r => r with { Pinned = pinned });

    /// <summary>Ponto da #691: a incursão desgasta (ou alivia) a linha; 1 = no limite.</summary>
    public void Strain(Guid id, double strain) => Change(id, r => r with { Strain = Math.Clamp(strain, 0, 1) });

    private void Change(Guid id, Func<UniverseRecord, UniverseRecord> change)
    {
        if (_universes.TryGetValue(id, out var record)) _universes[id] = change(record);
    }

    /// <summary>O ponto único por onde um acontecimento entra na história de dois (ou mais) universos: aparece na linha do tempo de cada
    /// um, com a data local. A data omitida é a de agora em cada lado.</summary>
    public MultiversalEvent Append(string kind, IReadOnlyList<Guid> universes, string payload, IReadOnlyList<long>? atMs = null, long? causeId = null, EventPerson? who = null)
    {
        if (universes.Count == 0) throw new ArgumentException("evento multiversal sem universo", nameof(universes));
        if (atMs is not null && atMs.Count != universes.Count) throw new ArgumentException("uma data por universo", nameof(atMs));
        var evt = new MultiversalEvent(NextEvent++, kind, [.. universes],
            atMs is not null ? [.. atMs] : [.. universes.Select(id => Find(id) is { } u ? NowMs(u) : 0)], payload, causeId, who);
        _journal.Add(evt);
        if (_journal.Count > JournalCap) _journal.RemoveRange(0, _journal.Count - JournalCap);
        return evt;
    }

    /// <summary>A viagem de uma pessoa é uma só: a nova travessia substitui a anterior. A cópia dela em outra linha viaja por si.</summary>
    public void Open(OpenCrossing crossing)
    {
        _crossings.RemoveAll(c => c.Home == crossing.Home && c.Person == crossing.Person && c.SplitAt == crossing.SplitAt);
        _lost.RemoveAll(l => l.Home == crossing.Home && l.Person == crossing.Person && l.SplitAt == crossing.SplitAt);
        _crossings.Add(crossing);
    }

    /// <summary>Ele chegou. De volta à própria casa, ou sem casa para onde voltar (o universo dela acabou), a viagem acabou; em qualquer outro lugar ela segue aberta.</summary>
    public void Arrived(string crossingId)
    {
        int at = _crossings.FindIndex(c => c.Id == crossingId);
        if (at < 0) return;
        if (_crossings[at].Home == _crossings[at].To || Find(_crossings[at].Home) is { Ended: not null }) _crossings.RemoveAt(at);
        else _crossings[at] = _crossings[at] with { Waiting = null };
    }

    /// <summary>Ele morreu lá, em <paramref name="diedMs"/>: ninguém volta, e a casa dele e aquela linha já não se seguram por ele. Entra na história
    /// dos dois universos; a cópia que uma linha fez dele não é ele.</summary>
    public void Died(OpenCrossing crossing, string name, long diedMs)
    {
        _crossings.RemoveAll(c => c.Id == crossing.Id);
        if (Find(crossing.To) is not { } there || Find(crossing.Home) is not { } home) return;
        _lost.Add(new LostTraveler(crossing.Home, crossing.Person, crossing.To, there.Name, crossing.SplitAt));
        Append("died", [there.Id, home.Id], name, [diedMs, Across(there, diedMs, home)]);
    }

    /// <summary>#217: um poder o trouxe de volta lá onde morreu. A viagem dele segue de onde parou: as duas pontas voltam a se segurar por ele, ele
    /// pode voltar para casa, e a história dos dois universos conta também isto.</summary>
    public void CameBack(LostTraveler lost, string crossingId, string name, long atMs)
    {
        if (Find(lost.In) is not { } there || Find(lost.Home) is not { } home) return;
        Open(new OpenCrossing(crossingId, lost.Home, lost.Person, lost.In, SplitAt: lost.SplitAt));
        Append("returned", [there.Id, home.Id], name, [atMs, Across(there, atMs, home)]);
    }

    public IReadOnlyList<UniverseAnchor> AnchorsOf(UniverseRecord universe)
    {
        var anchors = new List<UniverseAnchor>();
        if (universe.ParentId is null) anchors.Add(UniverseAnchor.Root); // a raiz e o universo próprio: só saem por ordem
        if (universe.Id == ActiveId) anchors.Add(UniverseAnchor.Active);
        if (_crossings.Any(c => c.To == universe.Id)) anchors.Add(UniverseAnchor.Traveler);
        if (universe.Ended is null && _crossings.Any(c => c.Home == universe.Id)) anchors.Add(UniverseAnchor.HomeOfTraveler);
        if (_universes.Values.Any(u => u.ParentId == universe.Id)) anchors.Add(UniverseAnchor.LivingBranch);
        if (universe.Pinned) anchors.Add(UniverseAnchor.Pinned);
        if (Incursions?.OngoingOf(universe.Id) is not null) anchors.Add(UniverseAnchor.Incursion);
        return anchors;
    }

    /// <summary>1 = firme; ancorado, só o desgaste o baixa. Sem âncora, cai com o tempo até o prazo de abandono.</summary>
    public double Stability(UniverseRecord universe, MultiverseRules rules, long dayMs)
    {
        if (universe.Ended is not null) return 0;
        double held = 1 - universe.Strain;
        if (AnchorsOf(universe).Count > 0) return held;
        double grace = (double)rules.AbandonDays * dayMs;
        return grace <= 0 ? 0 : held * Math.Clamp(1 - (ElapsedMs - universe.LastVisitMs) / grace, 0, 1);
    }

    /// <summary>Ninguém a segura e o prazo passou: a próxima coleta pedida a leva.</summary>
    public bool IsLoose(UniverseRecord universe, MultiverseRules rules, long dayMs) =>
        universe.Ended is null && ElapsedMs - universe.LastVisitMs >= rules.AbandonDays * dayMs && AnchorsOf(universe).Count == 0;

    /// <summary>Quem uma coleta pedida leva, do esquecido há mais tempo ao mais recente (empate pelo id).</summary>
    public IReadOnlyList<UniverseRecord> Collectable(MultiverseRules rules, long dayMs) =>
        [.. _universes.Values.Where(u => IsLoose(u, rules, dayMs)).OrderBy(u => u.LastVisitMs).ThenBy(u => u.Id)];

    /// <summary>O universo foi apagado. O aberto não se apaga; se este ainda consta como tal, quem joga está num mundo que o registro não conhece.</summary>
    public void Remove(Guid id)
    {
        if (id == ActiveId) ActiveId = RootId;
        _universes.Remove(id);
        Incursions?.Vanished(this, id);
        _crossings.RemoveAll(c => c.Home == id || c.To == id);
        _lost.RemoveAll(l => l.Home == id);
    }

    /// <summary>Lugar da esfera no multiverso (unidade abstrata): a raiz no centro, a filha perto da mãe, o universo próprio longe. Sai só
    /// da seed e da linhagem: o mesmo em toda leitura.</summary>
    public double[] PositionOf(UniverseRecord universe)
    {
        if (universe.Id == RootId) return [0, 0, 0];
        double[] from = universe.ParentId is { } parent && Find(parent) is { } mother ? PositionOf(mother) : [0, 0, 0];
        double reach = universe.Kind == UniverseKind.Branch ? 10 : 60;
        ulong hash = StableHash.Mix(unchecked((long)universe.Seed));
        double x = Unit(hash), y = Unit(hash >> 21) * 0.5, z = Unit(hash >> 42);
        double length = Math.Max(0.05, Math.Sqrt(x * x + y * y + z * z));
        return [.. new[] { x, y, z }.Select((axis, i) => Math.Round(from[i] + axis / length * reach, 3))];
    }

    private static double Unit(ulong bits) => (bits & 0x1FFFFF) / (double)0x1FFFFF * 2 - 1;
}
