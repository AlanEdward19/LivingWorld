using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Scheduling;
using CrossingStages = LivingWorld.Simulation.Multiverse.Passages;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: o fim da incursão (#691, ADR-0069) sem parar o mundo aberto. Na véspera, quem está parado vive até o prazo, ao lado. No prazo o desfecho se decide na virada
// do dia, que é conta de registro. O universo que acaba acaba ao lado, até a virada seguinte; quem escapa parte junto e chega em levas, na hora marcada. Se quem acaba é o aberto, a casa de
// quem joga passa na hora, e o resto segue ao lado.
public sealed partial class MultiverseService
{
    /// <summary>Um universo parado já montado, vivido até onde precisa e gravado: o refúgio de amanhã, ou o que vai acabar.</summary>
    private sealed record Near(Guid Id, WorldState World, BufferingWorldEventSink Sink);

    /// <summary>O universo que era o aberto e acaba ao lado do refúgio. <paramref name="Known"/>: o que a última virada dele ainda deve ao registro.</summary>
    private sealed record Leaving(Guid Id, WorldState World, BufferingWorldEventSink Sink, List<Action> Known);

    private const int MaxReady = 2; // o outro lado da colisão e o refúgio: é o que o fim de um universo usa. Cada um pesa como o mundo aberto

    private readonly List<Near> _ready = []; // do mais antigo ao mais novo
    private Leaving? _ending;

    /// <summary>Mais um pronto: quem precisar dele segue deste mesmo mundo. Montar outro do disco só daria à coleta de memória mais mil pessoas para copiar, com todos parados.</summary>
    private void Ready(Near near)
    {
        _ready.RemoveAll(n => n.Id == near.Id);
        if (_ready.Count == MaxReady) _ready.RemoveAt(0); // o que está pronto há mais tempo sai: relido do disco, é o mesmo
        _ready.Add(near);
        Stand(_ending);
    }

    /// <summary>Os que estão montados agora, para os testes.</summary>
    public IReadOnlyList<(Guid Id, WorldState World)> Mounted { get { lock (_library.Gate) return [.. _ready.Select(n => (n.Id, n.World))]; } }

    private void Forget(Guid id)
    {
        if (_ready.RemoveAll(n => n.Id == id) > 0) Stand(_ending);
    }

    /// <summary>O pronto de <paramref name="id"/>, se ainda é o que está salvo: com a gravação falhada, ou outra mais nova no disco, vale o disco. Nulo = monte-o.</summary>
    private Near? ReadyOf(Guid id)
    {
        if (_ready.Find(n => n.Id == id) is not { } near) return null;
        if (_library.IsSaved(id, near.World)) return near;
        Forget(id);
        return null;
    }

    private void Stand(Leaving? leaving, bool forget = false)
    {
        if (forget) _ready.Clear();
        _ending = leaving;
        _library.HoldOpen([.. _ready.Select(n => (Guid?)n.Id), leaving?.Id]); // o arquivo deles não fecha: é nele que o fim se grava
    }

    /// <summary>Outro mundo foi montado do disco para <paramref name="id"/>, ou ele abriu: o que estava pronto já não é o de agora.</summary>
    private void Restored(Guid id) => Forget(id);

    /// <summary>#1060: o processo caiu na virada do prazo, com o mundo já gravado e o registro ainda não. O relógio do registro ficou atrás do mundo: é assim que ele guarda que a colisão estava
    /// em curso. A virada se refaz agora, antes do primeiro tick, e o fim vem no mesmo dia. Quem parou por outro motivo tem os dois relógios iguais, e nada acontece.</summary>
    private void Redo()
    {
        lock (_library.Gate)
        {
            var world = _host.Current;
            if (Slicing || world.Multiverse is null || _store.Of(_library.CurrentId) is not { Slices: null, Incursions: { } book } registry || registry.ActiveId != _library.CurrentId || !TurnsDay(world)) return;
            if (registry.Find(registry.ActiveId) is not { Ended: null } here) return;
            long elapsed = world.CurrentDate.TotalMilliseconds - here.OffsetMs;
            if (elapsed <= registry.ElapsedMs || !book.Records.Any(r => r is { Over: false, Lost: null } && r.Involves(here.Id) && r.DeadlineElapsedMs <= elapsed)) return;
            DayTurned(world);
        }
    }

    /// <summary>A primeira virada de dia em <paramref name="ms"/> ou depois, no calendário de quem tem essa data.</summary>
    private static long Midnight(long ms, long dayMs) => (ms + dayMs - 1) / dayMs * dayMs;

    /// <summary>Até que data (a dele) o universo parado vive hoje; nulo = nada. Na véspera do prazo vive o que falta, com a folga de <see cref="IncursionDebt.WaitDays"/>, até a primeira
    /// virada de dia dele no prazo ou depois.</summary>
    private static long? GoalToday(MultiverseRegistry registry, IncursionRecord record, Guid side, IncursionRules rules, long dayMs, long slice)
    {
        var parked = registry.Find(side)!;
        long goal = Midnight(record.DeadlineElapsedMs + parked.OffsetMs, dayMs);
        if (parked.SimulatedToMs >= goal) return null;
        if (record.DeadlineElapsedMs - registry.ElapsedMs <= dayMs) return Math.Min(goal, parked.SimulatedToMs + (slice + rules.Debt.WaitDays) * dayMs);
        return IncursionBook.DaysToLive(registry, record, side, rules, dayMs, slice) is > 0 and var days ? parked.SimulatedToMs + days * dayMs : null;
    }

    private static IEnumerable<Guid> Parked(MultiverseRegistry registry, IncursionRecord record) =>
        new[] { record.A.Universe, record.B.Universe }.Where(side => side != registry.ActiveId && registry.Find(side) is { Ended: null });

    private static bool Both(IncursionRecord record) => record.Outcome == IncursionOutcomeKind.Annihilated;

    /// <summary>O aberto é um dos que acabam: quem joga vai com quem escapa.</summary>
    private static bool Homeless(IncursionRecord record, Guid active) => record.Lost == active || (Both(record) && record.Involves(active));

    private const string EndedError = "Este universo acabou: não há para onde ir.";

    /// <summary>Ainda se vai a <paramref name="universe"/>. O que o prazo já condenou não vale desde essa virada, mesmo que o fim dele ainda corra ao lado: a resposta não depende da máquina.</summary>
    private static bool Stands(MultiverseRegistry registry, UniverseRecord universe) =>
        universe.Ended is null && registry.Incursions?.Records.Any(r => r is { Over: false, SettledElapsedMs: not null } && Homeless(r, universe.Id)) != true;

    /// <summary>Quem abria passagem para um universo que acabou: ela se desfaz, com o preço de volta, e a pessoa fica onde está, sabendo por quê.</summary>
    private static bool Unmake(Place place, List<Action> known)
    {
        bool changed = false;
        long now = place.World.CurrentDate.TotalMilliseconds;
        foreach (var crossing in (place.World.Multiverse!.Ongoing ?? []).Where(o => o.ToSeed is not null).ToArray())
            if (place.Registry.Universes.FirstOrDefault(u => u.Seed == crossing.ToSeed) is not { } to || !Stands(place.Registry, to))
            {
                if (!CrossingStages.Unmake(place.World, place.Context, crossing)) continue;
                changed = true;
                var npc = place.World.FindNpc(crossing.Npc)!;
                var who = PersonOf(place.World, npc.Id, npc.BirthDate);
                known.Add(() => Stayed(place.Registry, place.Id, npc.Name, who, CrossingRefusal.Gone, now));
            }
        foreach (var portal in (place.World.Multiverse!.Portals ?? []).Where(p => p.ToSeed is not null).ToArray()) // #1453
            if (place.Registry.Universes.FirstOrDefault(u => u.Seed == portal.ToSeed) is not { } to || !Stands(place.Registry, to))
            {
                LivingWorld.Simulation.Multiverse.Portals.Unmake(place.World, place.Context, portal);
                changed = true;
            }
        return changed;
    }

    /// <summary>O desfecho que o registro dá hoje, e quem acaba nele.</summary>
    private static IncursionRecord Fate(MultiverseRegistry registry, IncursionRules rules, IncursionRecord record)
    {
        var outcome = record.OutcomeId is null ? rules.AtDeadline(record.Grip, record.SharedOrigin) : OutcomeOf(rules, record);
        return record with
        {
            OutcomeId = outcome.Id,
            Outcome = outcome.Kind,
            Lost = outcome.Kind is IncursionOutcomeKind.Averted or IncursionOutcomeKind.Scarred ? null : record.Lost ?? IncursionBook.Weaker(registry, record),
        };
    }

    private static UniverseRecord? ShelterOf(MultiverseRegistry registry, string incursionId)
    {
        string source = $"refugio-{incursionId}";
        return registry.Universes.FirstOrDefault(u => u.Ended is null && u.ParentId is { } p && registry.Find(p) is { } mother && u.Seed == UniverseSeed.Branch(mother.Seed, u.DivergeMs, source));
    }

    /// <summary>A virada do dia em que o prazo acaba. Quem fica sente já o fim; quem acaba acaba ao lado, depois de gravar (<see cref="Press"/>). Sem o outro lado vivido até ali, ou sem o
    /// refúgio pronto (o desfecho mudou na última hora), a colisão espera mais um dia: é o dado que decide, nunca o tempo da máquina. Verdadeiro se algo mudou.</summary>
    private bool Decide(Place place, IncursionBook book, IncursionRules rules, long dayMs)
    {
        var (registry, id, world, ctx, _) = place;
        bool changed = false;
        foreach (var due in book.Records.Where(r => r is { Over: false, Lost: null } && r.DeadlineElapsedMs <= registry.ElapsedMs).ToArray())
        {
            if (Parked(registry, due).Any(side => GoalToday(registry, due, side, rules, dayMs, 1) is not null)) continue;
            var record = Fate(registry, rules, due);
            var outcome = OutcomeOf(rules, record);
            if (record.Lost is null)
            {
                book.End(registry, rules, due, outcome, registry.ElapsedMs);
                if (record.Involves(id)) Reflect(place, book, rules, book.Find(record.Id)!);
                changed = true;
                continue;
            }
            bool homeless = Homeless(record, id);
            if (homeless && Both(record) && ShelterOf(registry, record.Id) is null) continue;
            book.Put(record with { SettledElapsedMs = registry.ElapsedMs });
            if (!homeless && world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id) is { Over: false } theirs) IncursionSystem.Finish(world, ctx, rules, theirs, outcome);
            changed = true;
        }
        return changed;
    }

    /// <summary>A incursão em que o universo aberto acaba e quem joga ainda está nele; nulo = nenhuma.</summary>
    private static IncursionRecord? Boarding(MultiverseRegistry registry) =>
        registry.Incursions?.Records.FirstOrDefault(r => r is { Over: false, Lost: not null, SettledElapsedMs: not null } && Homeless(r, registry.ActiveId));

    /// <summary>O universo aberto acabou: quem joga passa com a casa dele, o refúgio vira o aberto, e o fim do que ficou corre ao lado. O portão fica preso só pelo tempo de uma família.</summary>
    private void Board(string incursionId, List<Action> known)
    {
        lock (_library.Gate)
        {
            if (Registry() is not { } registry || Boarding(registry) is not { } record || record.Id != incursionId) return;
            var (from, world, rules, book) = (registry.ActiveId, _host.Current, RulesHere(), registry.Incursions!);
            var to = Both(record) ? ShelterOf(registry, record.Id)!.Id : record.Other(from);
            if (ReadyOf(to) is null) Ready(new Near(to, _library.LoadDormant(to), new BufferingWorldEventSink())); // o processo caiu depois da véspera: monta de novo o que ela tinha deixado pronto
            var (_, refuge, news) = ReadyOf(to)!;
            var clock = _clockFor(refuge); // antes de alguém partir: se falhar, nada mudou
            var old = new Leaving(from, world, new BufferingWorldEventSink(), known);
            Stand(old);
            var ctx = ContextOf(world, old.Sink);
            WorldEnding.Recall(world, ctx);
            book.Put(record = record with { Riders = RidersOf(world, record.Riders) });
            record = Embark(registry, record, from, world, ctx, refuge.Seed, to, refuge.CurrentDate.TotalMilliseconds);
            if (!Both(record) && refuge.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id) is { Over: false } theirs)
                IncursionSystem.Finish(refuge, ContextOf(refuge, news), rules, theirs, OutcomeOf(rules, record));
            Land(registry, to, refuge, ContextOf(refuge, news), late: true);
            _library.Switch(to, refuge, _host, clock, old.Sink, news);
            Forget(to);
            registry.Append("entered", [from, to], "");
            if (record.Riders is null) _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
            else Seat(registry, record, keep: false);
            Persist(registry);
            Press(registry, book, rules, DayMs(refuge));
        }
    }

    /// <summary>As casas de quem joga partem primeiro, na leva zero. Refeita depois de uma queda, dá as mesmas travessias.</summary>
    private static IncursionRecord Embark(MultiverseRegistry registry, IncursionRecord record, Guid from, WorldState world, TickContext ctx, ulong toSeed, Guid to, long arrivesAtMs)
    {
        var taken = new HashSet<NpcId>();
        var families = new List<IReadOnlyList<TravelerCapsule>>();
        foreach (var rider in record.Riders ?? [])
        {
            if (world.FindNpc(rider.Body) is not { IsAlive: true } body || !taken.Add(body.Id)) continue;
            var home = body.Household is { } h && world.FindHousehold(h) is { } household ? household.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && (n.Id == body.Id || taken.Add(n.Id))) : [body];
            var ready = home.OrderByDescending(n => n.BirthDate.TotalMilliseconds).ThenBy(n => n.Id.Value).ToList().Where(n => Crossing.Ready(world, ctx, n)).ToList(); // quem morre da queda em que vinha fica aqui
            if (ready.Count > 0) families.Add([.. ready.Select(n => Crossing.Leave(world, ctx, n, toSeed))]);
        }
        Depart(registry, record.Id, from, to, families, _ => (0, arrivesAtMs));
        record = record with { Riders = record.Riders?.Select(r => families.SelectMany(f => f).FirstOrDefault(c => c.FromBody == r.Body) is { } mine ? r with { CrossingId = mine.CrossingId } : r).ToArray() };
        registry.Incursions!.Put(record);
        return record;
    }

    private static void Depart(MultiverseRegistry registry, string incursion, Guid from, Guid to, IReadOnlyList<IReadOnlyList<TravelerCapsule>> families, Func<int, (int Wave, long AtMs)> when)
    {
        for (int family = 0; family < families.Count; family++)
            foreach (var capsule in families[family])
                registry.Open(new OpenCrossing(capsule.CrossingId, registry.Universes.FirstOrDefault(u => u.Seed == capsule.HomeSeed)?.Id ?? from, capsule.Home, to, capsule, when(family).AtMs, capsule.SplitAt,
                    new FlightSeat(incursion, when(family).Wave, family)));
    }

    /// <summary>As levas que chegam a este mundo agora. <paramref name="late"/>: na virada do dia (e ao abrir), também a que uma queda ou uma ausência deixou passar da hora.</summary>
    private static bool Land(MultiverseRegistry registry, Guid id, WorldState world, TickContext ctx, bool late)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var flying = registry.Crossings.Where(c => c is { Seat: not null, Waiting: not null } && c.To == id).ToArray();
        if (!flying.Any(c => late ? c.ArrivesAtMs <= now : c.ArrivesAtMs == now)) return false;
        var here = world.Multiverse!.Travelers.Select(t => t.CrossingId).ToHashSet(StringComparer.Ordinal);
        bool any = false;
        foreach (var flight in flying.GroupBy(c => (c.Seat!.Incursion, Seed: c.Waiting!.FromSeed)).OrderBy(g => g.Key.Incursion, StringComparer.Ordinal).ThenBy(g => g.Key.Seed))
        {
            IReadOnlyList<TravelerCapsule>? people = null;
            foreach (var wave in flight.Where(c => (late ? c.ArrivesAtMs <= now : c.ArrivesAtMs == now) && !here.Contains(c.Id)).GroupBy(c => c.Seat!.Wave).OrderBy(g => g.Key))
            {
                Exodus.Land(world, ctx, flight.Key.Incursion, wave.Key, registry.Universes.FirstOrDefault(u => u.Seed == flight.Key.Seed)?.Name ?? "",
                    [.. wave.GroupBy(c => c.Seat!.Family).OrderBy(f => f.Key).Select(f => (IReadOnlyList<TravelerCapsule>)[.. f.Select(c => c.Waiting!)])],
                    people ??= [.. flight.Select(c => c.Waiting!)]);
                any = true;
            }
        }
        return any;
    }

    /// <summary>Uma hora cheia do mundo aberto. Quem chega ainda conta como a caminho no registro até a virada do dia: uma queda antes do save repete a chegada, e ninguém se duplica.</summary>
    private void HourTurned(WorldState world)
    {
        if (world.Multiverse is null) return;
        lock (_library.Gate)
            if (ReferenceEquals(world, _host.Current) && _store.Of(_library.CurrentId) is { } registry)
            {
                Land(registry, _library.CurrentId, world, _library.ContextOf(world), late: false);
                if (Touched(world)) Collide(Open(registry, _library.CurrentId));
            }
    }

    /// <summary>Uma incursão decidida acaba, ao lado do mundo aberto: o povo sente, quem escapa parte, o resto morre com o mundo dele, e fica a ficha do que houve.</summary>
    private void Perish(MultiverseRegistry registry, string incursionId)
    {
        IncursionRecord record;
        IncursionRules rules;
        lock (_library.Gate)
        {
            if (registry.Incursions!.Find(incursionId) is not { Over: false, Lost: not null } found) return;
            (record, rules) = (found, RulesHere());
        }
        var outcome = OutcomeOf(rules, record);
        if (_ending is { Known.Count: > 0 } last) // quem partiu dele na última virada ia, talvez, para o outro que acaba: o registro os conhece antes de qualquer um dos dois acabar
        {
            _library.WaitDaySave(last.Id); // o último dia dele ainda pode estar se codificando
            SaveDormant(last.Id, last.World, last.Sink);
            lock (_library.Gate) Learn(registry, last.Known);
        }
        foreach (var id in Both(record) ? new[] { record.Lost!.Value, record.Other(record.Lost.Value) } : [record.Lost!.Value]) End(registry, id, record, outcome, rules);
        lock (_library.Gate)
        {
            registry.Incursions!.End(registry, rules, registry.Incursions.Find(record.Id)!, outcome, record.SettledElapsedMs ?? registry.ElapsedMs);
            Stand(null, forget: true);
            Persist(registry);
        }
    }

    private void End(MultiverseRegistry registry, Guid id, IncursionRecord record, IncursionOutcomeRule outcome, IncursionRules rules)
    {
        lock (_library.Gate)
            if (registry.Find(id) is not { Ended: null }) return; // já acabou, antes de uma queda no meio
        WorldState world;
        BufferingWorldEventSink sink;
        if (_ending is { } old && old.Id == id)
        {
            _library.WaitDaySave(id);
            (world, sink) = (old.World, old.Sink);
        }
        else
        {
            long settled;
            lock (_library.Gate) settled = Math.Max(registry.Find(id)!.SimulatedToMs, (record.SettledElapsedMs ?? 0) + registry.Find(id)!.OffsetMs);
            (_, world, sink) = PayDebt(registry, id, settled, stopping: false)!; // o que falta até a hora em que se decidiu; depois de uma queda, o último dia é vivido de novo
        }
        var ctx = ContextOf(world, sink);
        void Save() => SaveDormant(id, world, sink);

        OpenCrossing[] coming;
        Guid? to;
        lock (_library.Gate)
        {
            coming = [.. registry.Crossings.Where(c => c.To == id && c.Waiting is not null)]; // quem vinha a caminho chega a tempo do fim
            to = !Both(record) ? record.Other(id) : ShelterOf(registry, record.Id)?.Id;
        }
        foreach (var crossing in coming) Receive(world, ctx, crossing.Waiting!);
        List<Action> known = [];
        bool routed;
        lock (_library.Gate) routed = Route(new Place(registry, id, world, ctx, Save), known); // ninguém que já saiu dele fica sem destino quando ele acaba
        if (coming.Length > 0 || routed)
        {
            Save();
            lock (_library.Gate)
            {
                foreach (var crossing in coming) registry.Arrived(crossing.Id);
                Learn(registry, known);
            }
        }
        var rift = world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id);
        if (rift is { Over: false }) IncursionSystem.Finish(world, ctx, rules, rift, outcome);
        WorldEnding.Recall(world, ctx);

        var capsules = new List<IReadOnlyList<TravelerCapsule>>();
        int aboard = 0;
        ulong toSeed = 0;
        if (to is { } refuge)
        {
            lock (_library.Gate)
            {
                toSeed = registry.Find(refuge)!.Seed;
                record = registry.Incursions!.Find(record.Id)!;
                // nada se repete quando eles já foram; depois de uma queda, partem de novo com as mesmas travessias
                if (record.Riders is { } riders && riders.Any(r => world.FindNpc(r.Body) is { IsAlive: true })) Embark(registry, record, id, world, ctx, toSeed, refuge, RefugeNow(registry, refuge));
                aboard = registry.Crossings.Count(c => c.Seat is { Wave: 0 } seat && seat.Incursion == record.Id && c.Waiting?.FromSeed == world.Seed);
            }
        }
        var families = Exodus.InOrder(WorldEnding.Escapees(world, ctx, rift, record.Id, outcome.Escape), rift);
        if (to is not null) families = [.. families.Select(f => (IReadOnlyList<Npc>)[.. f.Where(n => Crossing.Ready(world, ctx, n))]).Where(f => f.Count > 0)]; // antes da conta: quem morre da queda em que vinha morreu aqui
        int population = world.AliveNpcIndex.Alive.Count + aboard, escaped = aboard;
        if (to is { } shelter)
        {
            foreach (var family in families) capsules.Add([.. family.Select(n => Crossing.Leave(world, ctx, n, toSeed))]);
            foreach (var capsule in capsules.SelectMany(c => c)) CapsuleOnce.Prepare(capsule);
            escaped += capsules.Sum(c => c.Count);
            Save(); // a origem com as cápsulas; o registro com todos a caminho; e só então a origem quitada
            var waves = rules.Flight.Waves([.. capsules.Select(c => c.Count)]);
            lock (_library.Gate)
            {
                long now = RefugeNow(registry, shelter), dayMs = DayMs(world), first = Midnight(now + 1, dayMs); // é na virada seguinte que o registro já os conhece, qualquer que seja a máquina
                Depart(registry, record.Id, id, shelter, capsules, family => (waves[family] + 1, first + waves[family] * (long)rules.Flight.WaveHours * WorldMillis.PerHour));
                if (escaped > 0) registry.Append("incursion.refugees", [id, shelter], $"{record.Id}|{escaped}", [world.CurrentDate.TotalMilliseconds, now], record.JournalId);
                Persist(registry);
            }
            foreach (var absent in world.Multiverse.Absent.Where(a => a.InTransit is not null).ToArray()) Crossing.Settle(world, absent.CrossingId);
        }
        Third();
        int dead = WorldEnding.Finish(world, ctx, record.Id, outcome);
        Third();
        lock (_library.Gate) registry.End(id, new UniverseEnd(world.CurrentDate.TotalMilliseconds, record.Id, outcome.Id, population, escaped, dead, WorldEnding.Coin(world), WorldEnding.Goods(world)));
        Save();
        Third();
    }

    private long RefugeNow(MultiverseRegistry registry, Guid refuge) => refuge == _library.CurrentId ? _host.Current.CurrentDate.TotalMilliseconds : registry.NowMs(registry.Find(refuge)!);

    /// <summary>Um terço do fim de um universo passou: só o passo das horas do aberto olha isto (<see cref="Behind"/>).</summary>
    private void Third() => Interlocked.Add(ref _sliceLived, EndDays * DayMs(_host.Current) / WorldMillis.PerHour / 3);

    private const long EndDays = 6; // quantos dias de fatia vale, no passo das horas, o fim de um universo

    /// <summary>Na véspera: se o desfecho que vem por aí tira o chão de quem joga, o refúgio já fica montado, vivido até uma virada de dia. Com os dois no fim, ele é aberto agora.</summary>
    private void PrepareRefuge(MultiverseRegistry registry, string incursionId)
    {
        Guid? to;
        Place here;
        IncursionRecord fate;
        lock (_library.Gate)
        {
            if (registry.Incursions!.Find(incursionId) is not { Over: false } record) return;
            fate = Fate(registry, RulesHere(), record);
            if (!Homeless(fate, registry.ActiveId)) return;
            to = Both(fate) ? ShelterOf(registry, incursionId)?.Id : fate.Other(registry.ActiveId);
            here = Open(registry, registry.ActiveId);
        }
        to ??= Shelter(registry, incursionId, fate.StartElapsedMs, here).Id;
        long until;
        lock (_library.Gate)
        {
            until = Midnight(registry.Find(to.Value)!.SimulatedToMs, DayMs(here.World));
            if (ReadyOf(to.Value) is { } near && near.World.CurrentDate.TotalMilliseconds >= until) return;
        }
        PayDebt(registry, to.Value, until, stopping: false);
    }
}
