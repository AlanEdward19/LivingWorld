using System.Globalization;
using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Api.Multiverse;

/// <summary>Quem atravessa com o pedido. <paramref name="PlayerId"/> assume o corpo que chega; <paramref name="ByOrder"/> (admin) não
/// precisa de meio nem rola; <paramref name="Paid"/>: o poder já foi invocado dentro do mundo, falta só a história ceder.
/// <paramref name="PowerId"/>: o poder com que quem joga disse que vai (#1167); nulo = o melhor que tiver. <paramref name="SeenDeathPercent"/>: o risco de morrer que ele leu (#1158).
/// <paramref name="Request"/>: o pedido que uma travessia em etapas deixou (#1166): a história já respondeu, e ele diz quem vai junto.</summary>
public sealed record Voyager(NpcId Npc, string? PlayerId = null, bool ByOrder = false, bool Paid = false, CrossingRequest? Request = null, string? PowerId = null, double? SeenDeathPercent = null, CellCoord? Look = null);

// Parte de MultiverseService: a pessoa que atravessa (o corpo, a cápsula, a chegada) e as travessias que o próprio mundo pediu.
public sealed partial class MultiverseService
{
    /// <summary>Quem é o viajante do pedido de um jogador: o corpo que ele conduz agora.</summary>
    public Voyager? VoyagerOf(string playerId)
    {
        lock (_library.Gate)
            return LivingWorld.Simulation.Players.PlayerCommands.ControlledBy(_host.Current, playerId) is { } npc ? new Voyager(npc.Id, playerId) : null;
    }

    private static string? Unfit(WorldState world, Voyager voyager, out Npc? npc, out int status)
    {
        npc = world.FindNpc(voyager.Npc);
        status = npc is null ? 404 : 409;
        if (npc is null) return "npcId: pessoa desconhecida neste universo";
        if (!npc.IsAlive) return "npcId: só quem está vivo e presente atravessa";
        // trocar de universo troca o mundo de todos: como dormir acelerando, só quem joga sozinho decide por si
        return voyager is { ByOrder: false, PlayerId: { } player } && world.Npcs.Any(n => n.IsAlive && n.ControllerId is { } other && other != player)
            ? "Só dá para atravessar jogando sozinho: há outro jogador neste universo." : null;
    }

    /// <summary>A história responde a quem vai: por ordem, sempre; quem já passou pela passagem traz a resposta dela. Quem joga só chega aqui sem ter começado
    /// uma (<see cref="Prepare"/>) se não tem com que abrir nenhuma.</summary>
    private Outcome<Rolled> Try(WorldState world, Npc npc, Voyager voyager, long? toMs) =>
        voyager.ByOrder ? new Rolled(new CrossingAttempt(ResolutionResult.Success, toMs, 0))
        : voyager.Request?.Rolled is { } rolled ? new Rolled(rolled)
        : voyager.Paid ? new Rolled(CrossingRoll.Attempt(world, _library.ContextOf(world), npc, toMs))
        : Outcome<Rolled>.Refuse(403, "Quem atravessa precisa de um poder ou de um artefato que abra o caminho.");

    private sealed record Rolled(CrossingAttempt Attempt);

    /// <summary>Quem pagou não foi: a linha não abriu ou a chegada foi recusada. Só devolve a quem ficou no universo de onde ia sair.</summary>
    private void GiveBack(WorldState world, Voyager voyager, CrossingRequest request)
    {
        lock (_library.Gate)
        {
            if (!ReferenceEquals(world, _host.Current) || world.FindNpc(voyager.Npc) is not { IsAlive: true } npc) return;
            var registry = _store.Of(_library.CurrentId);
            var why = registry is null ? CrossingRefusal.Held : WhyNot(registry, world, request, CrossingRefusal.Held);
            CrossingRoll.CallOff(world, _library.ContextOf(world), npc, request.Paid, why);
            LivingWorld.Simulation.Multiverse.Portals.Refuse(world, _library.ContextOf(world), request.Portal);
            _library.Save(world);
            if (registry is null) return;
            Stayed(registry, _library.CurrentId, npc.Name, PersonOf(world, npc.Id, npc.BirthDate), why, world.CurrentDate.TotalMilliseconds);
            Persist(registry);
        }
    }

    private static string Label(ResolutionResult result) => char.ToLowerInvariant(result.ToString()[0]) + result.ToString()[1..];

    private static string? Detail(CrossingAttempt attempt) => attempt.Result switch
    {
        ResolutionResult.PartialSuccess => $"A passagem saiu torta: custou {attempt.Injury} de saúde.",
        ResolutionResult.Failure => $"A história não cedeu: custou {attempt.Injury} de saúde.",
        ResolutionResult.CriticalFailure => $"A passagem se desfez em quem a abriu: custou {attempt.Injury} de saúde.",
        _ => null,
    };

    /// <summary>O que dizer a quem chegou: como a passagem saiu e o que não passou por ela.</summary>
    private static string? Detail(string? passage, List<LeftBehind> lost) =>
        LeftBehind.Tell(lost) is { } left ? passage is null ? left : $"{passage} {left}" : passage;

    private static TickContext ContextOf(WorldState world, BufferingWorldEventSink sink) => new(world, world.Rng, world.Scheduler, sink);

    /// <summary>Um universo com o que é preciso para mexer nele: aberto ou parado, a conta é a mesma.</summary>
    private sealed record Place(MultiverseRegistry Registry, Guid Id, WorldState World, TickContext Context, Action Save);

    /// <summary>Tira do universo quem abriu a passagem e quem passou junto, e os põe a caminho de <paramref name="to"/>. A ordem de gravação é a que não perde nem
    /// duplica ninguém numa queda: a origem com as cápsulas, uma vez só; o registro com todos a caminho; a origem quitada.</summary>
    private List<OpenCrossing> DepartAll(Place origin, Npc npc, UniverseRecord to, long arrivesAtMs, CrossingRequest? request = null)
    {
        var known = new List<Action>();
        var crossings = LeaveAll(origin, npc, to, arrivesAtMs, request, known);
        Commit(origin, known);
        return crossings;
    }

    /// <summary>Sai quem abriu a passagem e, logo atrás, quem passou junto (#1166), cada um na sua travessia, ainda sem gravar nada. O que entra em <paramref name="known"/> é o que o registro
    /// fica sabendo, e só pode saber depois de a origem estar gravada. Vazia: quem abriu a passagem morreu da queda em que vinha, e ninguém vai.</summary>
    private static List<OpenCrossing> LeaveAll(Place origin, Npc npc, UniverseRecord to, long arrivesAtMs, CrossingRequest? request, List<Action> known)
    {
        if (!Crossing.Ready(origin.World, origin.Context, npc)) return [];
        var gone = new List<OpenCrossing> { Leave(origin, npc, to, arrivesAtMs, request, known) };
        foreach (var id in request?.With ?? [])
            if (origin.World.FindNpc(id) is { IsAlive: true, ControllerId: null } other && Crossing.Ready(origin.World, origin.Context, other)) gone.Add(Leave(origin, other, to, arrivesAtMs, request, known));
        return gone;
    }

    private static OpenCrossing Leave(Place origin, Npc npc, UniverseRecord to, long arrivesAtMs, CrossingRequest? request, List<Action> known)
    {
        var (_, _, world, ctx, _) = origin;
        var capsule = Crossing.Leave(world, ctx, npc, to.Seed, request);
        return Tell(origin, npc.Name, to, arrivesAtMs, capsule, known);
    }

    /// <summary>O que o registro fica sabendo de quem saiu, quando a origem estiver gravada.</summary>
    private static OpenCrossing Tell(Place origin, string name, UniverseRecord to, long arrivesAtMs, TravelerCapsule capsule, List<Action> known)
    {
        var (registry, from, world, _, _) = origin;
        var home = registry.Universes.FirstOrDefault(u => u.Seed == capsule.HomeSeed)?.Id ?? from;
        var crossing = new OpenCrossing(capsule.CrossingId, home, capsule.Home, to.Id, capsule, arrivesAtMs, capsule.SplitAt);
        var who = new EventPerson(capsule.HomeSeed, capsule.Home, world.FindNpc(capsule.FromBody)!.BirthDate.TotalMilliseconds);
        known.Add(() =>
        {
            registry.Open(crossing);
            registry.Append("crossed", [from, to.Id], name, [capsule.LeftAtMs, arrivesAtMs], who: who);
            Crossing.Settle(world, crossing.Id);
        });
        return crossing;
    }

    /// <summary>Grava a origem uma vez e conta ao registro quem partiu. Se ela não se grava, ninguém partiu: todos voltam a si ali mesmo.</summary>
    private void Commit(Place origin, List<Action> known)
    {
        try { origin.Save(); }
        catch
        {
            known.Clear();
            Recover(origin.Registry, origin.World, origin.Context);
            throw;
        }
        Learn(origin.Registry, known);
    }

    /// <summary>Quem estava a caminho chega. Repetir não duplica: quem já está, está.</summary>
    private static NpcId Receive(WorldState world, TickContext ctx, TravelerCapsule capsule, List<LeftBehind>? lost = null) =>
        Crossing.Here(world, capsule) ?? Crossing.Arrive(world, ctx, capsule, lost).Id;

    /// <summary>Troca o universo aberto, com <paramref name="voyager"/> se alguém atravessa. Quem conduz outro corpo aqui o solta pela
    /// regra da saída (o corpo segue a vida dele); a velocidade e a pausa continuam como estavam. Devolve o corpo de quem chegou.
    /// O portão é preso duas vezes, cada uma pelo tempo de uma gravação: na partida e na troca.</summary>
    private NpcId? Arrive(MultiverseRegistry registry, WorldState origin, Guid id, WorldState world, Voyager? voyager, List<LeftBehind>? lost = null)
    {
        Guid from;
        List<OpenCrossing> crossings = [];
        bool own = false;
        var mode = PossessionMode.Common;
        lock (_library.Gate)
        {
            SameWorld(origin);
            from = registry.ActiveId;
            if (voyager is not null)
            {
                if (Unfit(origin, voyager, out var npc, out _) is { } unfit) throw new WorldBusyException(unfit);
                own = voyager.PlayerId is not null && npc!.PlayerCharacterOf == voyager.PlayerId;
                mode = npc!.ControlMode ?? PossessionMode.Common;
                crossings = DepartAll(new Place(registry, from, origin, _library.ContextOf(origin), () => _library.Save(origin)), npc,
                    registry.Find(id)!, world.CurrentDate.TotalMilliseconds, voyager.Request);
                if (crossings.Count == 0) throw new WorldBusyException($"npcId: {npc!.Name} morreu da queda antes de partir. A passagem se fechou.");
            }
        }
        NpcId? body = null;
        if (crossings.Count > 0)
        {
            var sink = new BufferingWorldEventSink();
            foreach (var crossing in crossings)
            {
                var arrived = Receive(world, ContextOf(world, sink), crossing.Waiting!, body is null ? lost : null);
                body ??= arrived; // o primeiro é quem abriu
            }
            _library.SaveDormant(id, world, sink); // o que aconteceu ao chegar é da história de lá
        }
        lock (_library.Gate)
        {
            SameWorld(origin);
            _players.ReleaseBodiesOnOpen();
            _library.Switch(id, world, _host, _clockFor(world));
            foreach (var crossing in crossings) registry.Arrived(crossing.Id);
            if (body is { } arrived && voyager!.PlayerId is { } self) _players.Supersede(self, arrived, own); // o outro eu dele, conduzido no save, segue a vida
            _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
            if (body is { } mine && voyager!.PlayerId is { } player)
            {
                if (own) world.FindNpc(mine)!.MarkPlayerCharacter(player);
                _players.Embody(player, mine, mode);
            }
            _simulation.ReleaseCareHold(); // #1187: atravessar é uma ordem. Se o corpo chega em perigo, o mundo novo avisa e para de novo
            registry.Append("entered", [from, id], "");
            Persist(registry);
            return body;
        }
    }

    /// <summary>A virada do dia do universo aberto, avisada pelo relógio dele (quem o faz andar já tem o portão).</summary>
    private void DayTurned(WorldState world)
    {
        if (world.Multiverse is null) return;
        lock (_library.Gate)
        {
            if (!ReferenceEquals(world, _host.Current)) return;
            bool midnight = TurnsDay(world);
            if (!midnight && !StillAsking(world)) return;
            Settle();
            if (Sync(_library.CurrentId, world, turning: midnight) is not { } registry) return;
            var place = new Place(registry, _library.CurrentId, world, _library.ContextOf(world), () => _library.Save(world));
            if (midnight)
            {
                Attend(place);
                return;
            }
            var known = new List<Action>();
            if (Answer(place, world.Multiverse.Requests.Where(r => r.Rolled is not null), known)) Commit(place, known);
        }
    }

    private static bool TurnsDay(WorldState world) => world.CurrentDate is { Hour: 0, MillisecondOfHour: 0 };

    /// <summary>#1166: no meio do dia, quem já passou por uma passagem em etapas não espera a virada. Num dia em que dois universos se tocam o registro é também da fatia que corre ao lado, e a
    /// história não pode depender de qual dos dois escreveu primeiro (#691): quem ninguém conduz sai daqui já, e o registro só o conhece na virada (<see cref="Route"/>), que é quando ele chegaria
    /// de qualquer modo. Quem joga vai até o fim, porque a ida dele espera a fatia. Verdadeiro se ainda há quem o registro tenha de atender agora.</summary>
    private bool StillAsking(WorldState world)
    {
        var passed = world.Multiverse!.Requests.Where(r => r.Rolled is not null).ToArray();
        if (passed.Length == 0 || _store.Of(_library.CurrentId) is not { } registry || !Shared(registry, world)) return passed.Length > 0;
        var ctx = _library.ContextOf(world);
        bool still = false;
        foreach (var request in passed)
        {
            if (world.FindNpc(request.Npc) is { IsAlive: true, ControllerId: not null })
            {
                still = true;
                continue;
            }
            world.TouchMultiverse().Answered(request);
            if (!request.Rolled!.Value.Opened || world.FindNpc(request.Npc) is not { } opener || !Crossing.Ready(world, ctx, opener)) continue; // sem quem a abriu, ninguém vai (como em Grant)
            foreach (var npc in new[] { request.Npc }.Concat(request.With ?? []).Select(world.FindNpc).OfType<Npc>().Where(n => n is { IsAlive: true, ControllerId: null }).ToArray())
                if (Crossing.Ready(world, ctx, npc)) Crossing.LeaveBound(world, ctx, npc, request);
        }
        return still;
    }

    /// <summary>Hoje há, ou houve desde a última virada, uma colisão no multiverso: uma fatia pode estar escrevendo no registro. É conta de datas, a mesma em qualquer máquina.</summary>
    private bool Shared(MultiverseRegistry registry, WorldState world)
    {
        if (registry.Incursions is not { } book || registry.Find(_library.CurrentId) is not { } here) return false;
        long now = world.CurrentDate.TotalMilliseconds, today = now - now % DayMs(world) - here.OffsetMs;
        return book.Records.Any(r => !r.Over || r.EndedElapsedMs >= today);
    }

    /// <summary>Diz aonde chega quem passou no meio de um dia de colisão, com a hora em que passou. Se não há para onde, ele volta a si, como quem abriu a passagem para lugar nenhum.</summary>
    private bool Route(Place place, List<Action> known)
    {
        var (registry, id, world, ctx, _) = place;
        bool changed = false;
        while (world.Multiverse!.Absent.FirstOrDefault(a => a.Bound is not null) is { Bound: { } request, InTransit: { } lead } first)
        {
            changed = true;
            var together = world.Multiverse.Absent.Where(a => a.Bound?.Npc == request.Npc && a.Bound.AtMs == request.AtMs).ToArray();
            (UniverseRecord Universe, long AtMs)? to = null;
            if (request.ToMs is not null)
            {
                if (Full(registry, world.Multiverse.Rules) is null) to = Past(place, request, request.Rolled!.Value.ToMs!.Value, first.LeftAtMs, known);
            }
            else if (Target(registry, id, request, lead.HomeSeed) is { } universe) to = (universe, MultiverseRegistry.Across(registry.Find(id)!, first.LeftAtMs, universe));
            foreach (var absent in together)
            {
                if (to is not { } there)
                {
                    var back = Crossing.Undo(world, ctx, absent);
                    Refused(place, back, request, known, opener: absent.Home == request.Npc);
                    continue;
                }
                world.TouchMultiverse().Routed(absent.CrossingId, there.Universe.Seed);
                Tell(place, world.FindNpc(absent.Home)!.Name, there.Universe, there.AtMs, absent.InTransit!, known);
            }
        }
        return changed;
    }

    private const string StayedEvent = "crossing.refused";

    /// <summary>A passagem se abriu e ninguém foi: o destino escolhido deixou de existir, e o que ela custou volta; ou não havia nenhum, e é uma falha. Quem ia junto não paga nada. O motivo vai
    /// para o registro, que quem administra lê, e para o diário da pessoa.</summary>
    private void Refused(Place place, Npc npc, CrossingRequest request, List<Action> known, bool opener = true)
    {
        var (registry, id, world, ctx, _) = place;
        var why = WhyNot(registry, world, request, CrossingRefusal.Nowhere);
        if (!opener) CrossingRoll.Stay(world, ctx, npc, why);
        else if (why == CrossingRefusal.Gone) CrossingRoll.CallOff(world, ctx, npc, request.Paid, why);
        else CrossingRoll.Fizzle(world, ctx, npc, why);
        if (opener) LivingWorld.Simulation.Multiverse.Portals.Refuse(world, ctx, request.Portal);
        long now = world.CurrentDate.TotalMilliseconds;
        var who = PersonOf(world, npc.Id, npc.BirthDate);
        known.Add(() => Stayed(registry, id, npc.Name, who, why, now));
    }

    private static void Stayed(MultiverseRegistry registry, Guid id, string name, EventPerson who, CrossingRefusal why, long atMs) =>
        registry.Append(StayedEvent, [id], $"{name}: {CrossingRoll.Tell(why)}", [atMs], who: who);

    private static EventPerson PersonOf(WorldState world, NpcId npc, WorldDate birth) =>
        world.Multiverse?.LinkOf(npc) is { } link ? new(link.HomeSeed, link.Home, birth.TotalMilliseconds) : new(world.Seed, npc, birth.TotalMilliseconds);

    private CrossingRefusal WhyNot(MultiverseRegistry registry, WorldState world, CrossingRequest request, CrossingRefusal otherwise) =>
        request.ToMs is not null ? Full(registry, world.Multiverse!.Rules) is null ? otherwise : CrossingRefusal.Full
        : request.ToSeed is { } seed && !registry.Universes.Any(u => u.Seed == seed && Stands(registry, u)) ? CrossingRefusal.Gone : otherwise;

    private static UniverseRecord? Target(MultiverseRegistry registry, Guid from, CrossingRequest request, ulong homeSeed) =>
        request.ToSeed is { } seed ? registry.Universes.FirstOrDefault(u => u.Seed == seed && u.Id != from && Stands(registry, u)) : Nearest(registry, from, homeSeed);

    /// <summary>A mesma virada num universo parado que está sendo vivido. Quem ele grava é só dele: o portão fica livre enquanto o mundo é serializado, e o aberto não para (#691).</summary>
    private void DayTurnedDormant(Guid id, WorldState world, BufferingWorldEventSink sink)
    {
        Place place;
        var known = new List<Action>();
        bool changed, midnight = TurnsDay(world);
        lock (_library.Gate)
        {
            if (_store.Of(id) is not { } registry) return;
            place = new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
            changed = midnight ? Cross(place, known) : Answer(place, world.Multiverse!.Requests.Where(r => r.Rolled is not null), known);
        }
        if (changed) place.Save();
        lock (_library.Gate)
        {
            Learn(place.Registry, known);
            if (!midnight) return;
            bool lived = Collide(place, out _);
            lived |= Unmake(place, known); // a passagem que se desfez também se grava: senão o dia revivido a desfaria, e contaria, outra vez
            if (!lived)
            {
                Learn(place.Registry, known);
                return;
            }
            _behindWorld = true;
        }
        KeepAside(place, () => Learn(place.Registry, known));
    }

    private void HourTurnedDormant(Guid id, WorldState world, BufferingWorldEventSink sink)
    {
        Place place;
        lock (_library.Gate)
        {
            if (_store.Of(id) is not { } registry) return;
            place = new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
            Land(registry, id, world, place.Context, late: false);
            if (!Touched(world) || !Collide(place, out _)) return;
            _behindWorld = true;
        }
        KeepAside(place);
    }

    /// <summary>Alguém rasgou a fronteira ou fechou a fenda nesta hora? Vale já na hora cheia, sem esperar a virada do dia (#695).</summary>
    private static bool Touched(WorldState world)
    {
        if (world.Multiverse?.Deeds is not { Count: > 0 } deeds) return false;
        foreach (var deed in deeds)
            if (deed.Kind is IncursionDeedKind.Tear or IncursionDeedKind.Mend) return true;
        return false;
    }

    /// <summary>A virada do dia do universo aberto. O mundo inteiro espera por ela: atravessem quantos atravessarem, vire a etapa que virar, ele é gravado uma vez só (#691).
    /// No laço, essa gravação é a do dia, que se codifica ao lado do relógio: o registro aprende, e a fatia começa, quando ela entra no banco. Só o jogador que vai
    /// partir não espera: grava já.</summary>
    private void Attend(Place place)
    {
        var (registry, _, world, _, _) = place;
        var known = new List<Action>();
        bool changed = Cross(place, known);
        changed |= Collide(place, out var press, turning: true);
        changed |= Unmake(place, known);
        if (Boarding(registry) is { } last) // este universo acabou: o que a virada dele deve ao registro se quita ao lado, com o fim dele
        {
            CallAway(last.Id, () =>
            {
                lock (_doors) Board(last.Id, known);
            });
            return;
        }
        if (!changed)
        {
            press?.Invoke();
            return;
        }
        if (_library.SavesDay && !_calledAway)
        {
            _library.SaveDaily(world);
            _turn = new Turn(world, Then, Time.GetTimestamp(), OwesToday(registry) ? _sliceTookMs : 0);
            (_hourOpen, _openedAt) = (-1, _turn.Began);
            return;
        }
        Commit(place, known);
        Then();

        void Then()
        {
            Persist(registry);
            Learn(registry, known);
            press?.Invoke();
        }
    }

    /// <summary>O que a virada de hoje ainda deve ao registro, à espera de o mundo dela estar gravado (<see cref="OnSaved"/>). Até lá ela conta como fatia em curso: ninguém mexe no
    /// registro no meio, e a história não depende de quando o save terminou. <paramref name="SliceMs"/> é só para o passo das horas: quanto deve levar a fatia que vem depois dele.</summary>
    private sealed record Turn(WorldState World, Action Then, long Began, double SliceMs);

    private volatile Turn? _turn;

    /// <summary>Espera o save da virada, se ainda falta. Se ele não entrou no banco, o registro não aprende nada e as travessias se desfazem (<see cref="Recover"/>). Só com o portão.</summary>
    private void Settle()
    {
        if (_turn is not { } turn) return;
        if (!_library.SavingDay) _library.SaveDaily(turn.World); // o banco recusou aquele save: o que se deve ao registro espera o próximo, e não se perde
        _library.FinishDailySave(wait: true);
        _turn = null;
    }

    /// <summary>O registro sabe de uma travessia só depois de o mundo que a viveu estar gravado: numa queda ali, ela se desfaz ou se repete, e ninguém some nem se duplica.</summary>
    private void Learn(MultiverseRegistry registry, List<Action> known)
    {
        if (known.Count == 0) return;
        foreach (var tell in known) tell();
        known.Clear();
        Persist(registry);
    }

    /// <summary>O que um universo deve ao multiverso a cada virada de dia: quem ficou no meio de uma travessia interrompida, quem morreu
    /// longe de casa, quem chega e quem pediu para partir. O instante é do mundo, nunca o de gravar: aberto ou parado, a história é a mesma.
    /// Verdadeiro se o mundo mudou e precisa ser gravado antes de o registro aprender o que está em <paramref name="known"/>.</summary>
    private bool Cross(Place place, List<Action> known)
    {
        var (registry, id, world, ctx, _) = place;
        bool changed = Recover(registry, world, ctx);
        long now = world.CurrentDate.TotalMilliseconds;
        changed |= Land(registry, id, world, ctx, late: true);
        var flying = registry.Crossings.Where(c => c is { Seat: not null, Waiting: not null } && c.To == id && c.ArrivesAtMs > now).Select(c => c.Seat!.Incursion).ToHashSet(StringComparer.Ordinal);
        foreach (var crossing in registry.Crossings.Where(c => c.To == id).ToArray())
        {
            if (crossing.Waiting is not { } capsule || crossing.ArrivesAtMs > now) continue;
            if (crossing.Seat is { } seat && (flying.Contains(seat.Incursion) || StillLeaving(registry, seat.Incursion))) continue; // quem ainda vem precisa saber quem já veio: a fuga se quita inteira
            Receive(world, ctx, capsule);
            known.Add(() => registry.Arrived(crossing.Id));
            changed = true;
        }
        foreach (var record in registry.Incursions?.Records.Where(r => r is { Over: true, Riders: not null }).ToArray() ?? [])
            if (ReferenceEquals(world, _host.Current) && record.Riders!.Any(r => world.Multiverse!.Travelers.Any(t => t.CrossingId == r.CrossingId))) // quem joga já retomou o corpo aqui
            {
                known.Add(() => registry.Incursions!.Seated(record.Id));
                changed = true;
            }
        Mourn(registry, id, TravelersOf(world));
        if (id == _library.CurrentId) _mourned = (new(world), now); // só o aberto tem save que acaba depois
        changed |= Route(place, known);
        return Answer(place, world.Multiverse!.Requests, known) || changed;
    }

    private bool Answer(Place place, IEnumerable<CrossingRequest> requests, List<Action> known)
    {
        var asked = requests.ToArray();
        foreach (var request in asked)
        {
            place.World.TouchMultiverse().Answered(request);
            Grant(place, request, known);
        }
        return asked.Length > 0;
    }

    /// <summary>A fuga ainda não acabou de sair: só quem joga chegou, e o universo dele acaba ao lado.</summary>
    private static bool StillLeaving(MultiverseRegistry registry, string incursion) => registry.Incursions?.Find(incursion) is { Over: false };

    /// <summary>Dos viajantes que estão em <paramref name="id"/>, os que morreram; e, dos que tinham morrido, os que um poder trouxe de volta (#217).</summary>
    private static void Mourn(MultiverseRegistry registry, Guid id, IReadOnlyList<SavedTraveler> travelers)
    {
        foreach (var lost in registry.Lost.Where(l => l.In == id).ToArray())
            if (registry.Find(lost.Home) is { } home
                && travelers.LastOrDefault(t => t.Link.HomeSeed == home.Seed && t.Link.Home == lost.Person && t.Link.SplitAt == lost.SplitAt) is { DiedMs: null } risen)
                registry.CameBack(lost, risen.Link.CrossingId, risen.Name, risen.AtMs);
        foreach (var crossing in registry.Crossings.Where(c => c.To == id && c.Waiting is null).ToArray())
            if (travelers.LastOrDefault(t => t.Link.CrossingId == crossing.Id) is { DiedMs: { } died } dead)
                registry.Died(crossing, dead.Name, died);
    }

    /// <summary>Um viajante como estava em <paramref name="AtMs"/>; <paramref name="DiedMs"/> nulo = vivo.</summary>
    private sealed record SavedTraveler(TravelerLink Link, string Name, long? DiedMs, long AtMs);

    private static IReadOnlyList<SavedTraveler> TravelersOf(WorldState world)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        return [.. (world.Multiverse?.Travelers ?? []).Select(link => world.FindNpc(link.Body) is { } body
            ? new SavedTraveler(link, body.Name, body.DeathDate?.TotalMilliseconds, now) : new SavedTraveler(link, "", now, now))];
    }

    /// <summary>Por que o personagem <paramref name="npc"/> do mundo aberto não volta mais; nulo = nada a dizer.</summary>
    private string? LostAbroad(NpcId npc)
    {
        lock (_library.Gate)
            return _host.Current.Multiverse?.IsAbsent(npc) == true && _store.Of(_library.CurrentId)?.Lost.LastOrDefault(l => l.Home == _library.CurrentId && l.Person == npc && l.SplitAt is null) is { } lost
                ? $"{_host.Current.FindNpc(npc)?.Name} morreu em outro universo ({LineNames.Modern(lost.InName)}) e não volta. Escolha outra pessoa ou crie um personagem." : null;
    }

    /// <summary>Uma cápsula que o registro não conhece é travessia que caiu no meio: a pessoa volta a si. As outras estão quitadas. Quem espera a virada para o registro o conhecer segue
    /// a caminho (<see cref="Route"/>).</summary>
    private static bool Recover(MultiverseRegistry registry, WorldState world, TickContext ctx)
    {
        bool changed = false;
        foreach (var absent in world.Multiverse!.Absent.Where(a => a is { InTransit: not null, Bound: null }).ToArray())
        {
            changed = true;
            if (registry.Crossings.Any(c => c.Id == absent.CrossingId)) Crossing.Settle(world, absent.CrossingId);
            else Crossing.Undo(world, ctx, absent);
        }
        return changed;
    }

    /// <summary>Leva adiante a travessia que um poder abriu dentro do mundo. O jogador vai junto do corpo que conduz, com o mundo parado nesta
    /// virada até ele partir; os outros partem sozinhos, e chegam quando a história do destino for vivida até ali. Sem para onde ir, ou com o
    /// multiverso cheio, a passagem falha em quem a abriu.</summary>
    private void Grant(Place place, CrossingRequest request, List<Action> known)
    {
        var (registry, id, world, ctx, _) = place;
        if (world.FindNpc(request.Npc) is not { IsAlive: true } npc) return;
        if (request.RiftTo is { } through) // #691: a fenda o levou, sem meio nem preço; quem alguém conduz, nunca, nem quem foi preso ou caiu entre o pedido e esta virada
        {
            if (npc.ControllerId is null && IncursionSystem.Walks(world, npc) && registry.Universes.FirstOrDefault(u => u.Seed == through && Stands(registry, u)) is { } beyond)
                LeaveAll(place, npc, beyond, MultiverseRegistry.Across(registry.Find(id)!, world.CurrentDate.TotalMilliseconds, beyond), null, known);
            return;
        }
        var target = request.ToMs is not null ? null : Target(registry, id, request, world.Multiverse!.LinkOf(npc.Id)?.HomeSeed ?? world.Seed);
        if (request.ToMs is null ? target is null : Full(registry, world.Multiverse!.Rules) is not null)
        {
            Refused(place, npc, request, known);
            if (npc.ControllerId is { } waiting && request is { ToMs: null, ToSeed: not null })
                (_job, _jobPlayer) = (new MultiverseJobView(Guid.NewGuid(), id, "refused", request.AtMs, request.AtMs, request.AtMs, 0, true, false, false, true, EndedError, npc.Id.Value), waiting);
            return;
        }
        if (npc.ControllerId is { } player && ReferenceEquals(world, _host.Current))
        {
            var voyager = new Voyager(npc.Id, player, Paid: true, Request: request);
            var hold = Hold(waits: true);
            var before = Running;
            _calledAway = true;
            _leaving = player;
            Following = Task.Run(async () =>
            {
                using (hold)
                {
                    var job = Guid.NewGuid();
                    string? refused;
                    string stage = "refused";
                    try
                    {
                        await before; // o avanço do próprio mundo, se era ele que corria, para nesta virada
                        _calledAway = false;
                        refused = request.ToMs is { } back ? Jump(back, true, request.LineName, request.Source, voyager).Error : await Visit(target!.Id, voyager, job);
                    }
                    catch (Exception e) { (refused, stage) = (e.Message, e is WorldBusyException ? "refused" : "failed"); } // um defeito não é um motivo: a tela não o lê a quem joga
                    _leaving = null;
                    if (!string.IsNullOrEmpty(refused)) CallOff(world, request, voyager, new MultiverseJobView(job, target?.Id ?? id, stage, request.AtMs, request.AtMs, request.AtMs, 0, true, false, false, true, refused, npc.Id.Value));
                }
            });
            return;
        }
        if (!Crossing.Ready(world, ctx, npc)) return; // antes de abrir linha para quem não vai
        var attempt = request.Rolled ?? CrossingRoll.Attempt(world, ctx, npc, request.ToMs);
        if (!attempt.Opened) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (target is not null) LeaveAll(place, npc, target, MultiverseRegistry.Across(registry.Find(id)!, now, target), request, known);
        else if (Past(place, request, attempt.ToMs!.Value, now, known) is { } line) LeaveAll(place, npc, line.Universe, line.AtMs, request, known);
        else Refused(place, npc, request, known);
    }

    /// <summary>A linha que se abre para quem saiu daqui em <paramref name="nowMs"/> rumo a <paramref name="toMs"/>; nulo = não se abriu.</summary>
    private (UniverseRecord Universe, long AtMs)? Past(Place place, CrossingRequest request, long toMs, long nowMs, List<Action> known)
    {
        var (registry, id, world, _, save) = place;
        // a hora é a da grade e o nome sai de quem, onde e quando: a mesma linha, viva este mundo aberto ou parado
        long aim = InstantGrid.Aim(world.Calendar, world.Multiverse!.Rules.Instants, toMs / WorldMillis.PerHour, nowMs / WorldMillis.PerHour,
            registry.Find(id)!.DivergeMs / WorldMillis.PerHour);
        if (known.Count > 0) // quem partiu antes nesta virada entra na história antes da linha nova
        {
            save();
            Learn(registry, known);
        }
        var opened = OpenBranch(registry, id, world, save, aim * WorldMillis.PerHour, null,
            string.Create(CultureInfo.InvariantCulture, $"{request.Source}-{request.Npc.Value}-{world.Seed:x}-{nowMs}"), numbered: false);
        return opened.Ok ? (registry.Find(opened.Value!.Id)!, opened.Value.AtMs) : null;
    }

    /// <summary>O que falta viver no destino pode passar do orçamento de um pedido: o poder já foi gasto, então segue em rodadas até chegar ou até
    /// o jogador cancelar, sempre com o mesmo <paramref name="jobId"/>. Devolve por que não foi (nulo: foi, rolou e falhou, ou foi cancelado).</summary>
    private async Task<string?> Visit(Guid id, Voyager voyager, Guid jobId)
    {
        lock (_library.Gate) _chain = jobId;
        try
        {
            while (true)
            {
                var entered = Enter(id, voyager, jobId);
                if (!entered.Ok) return entered.Error;
                await Running;
                lock (_library.Gate)
                {
                    if (_job is { Failed: true } failed) return failed.Stage == "refused" ? failed.Error : throw new InvalidOperationException(failed.Error);
                    if (!entered.Value!.Partial) return null;
                    if (_cancelled != jobId) continue;
                    _job = _job! with { Stage = "cancelled" };
                    return null;
                }
            }
        }
        finally
        {
            lock (_library.Gate) _chain = Guid.Empty;
        }
    }

    /// <summary>A passagem que o poder abriu foi recusada antes de qualquer tentativa: quem a abriu recebe de volta o que ela custou, o mundo
    /// registra que deu errado e o andamento diz por quê.</summary>
    private void CallOff(WorldState world, CrossingRequest request, Voyager voyager, MultiverseJobView job)
    {
        lock (_library.Gate)
        {
            (_job, _jobPlayer) = (job, voyager.PlayerId);
            GiveBack(world, voyager, request);
        }
    }

    /// <summary>A travessia do jogador pedida por poder dentro do mundo (os testes esperam por ela).</summary>
    public Task Following { get; private set; } = Task.CompletedTask;

    /// <summary>Para onde vai quem só abre a porta: para casa, se está longe dela; senão o universo mais próximo (empate por id).</summary>
    private static UniverseRecord? Nearest(MultiverseRegistry registry, Guid from, ulong homeSeed)
    {
        if (registry.Universes.FirstOrDefault(u => u.Seed == homeSeed && Stands(registry, u)) is { } home && home.Id != from) return home;
        double[] here = registry.PositionOf(registry.Find(from)!);
        return registry.Universes.Where(u => u.Id != from && Stands(registry, u))
            .OrderBy(u => registry.PositionOf(u).Zip(here, (a, b) => (a - b) * (a - b)).Sum()).ThenBy(u => u.Id).FirstOrDefault();
    }
}
