using System.Globalization;
using System.Text.Json;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>A travessia de uma pessoa (ADR-0068): sair de um universo com o corpo, a memória e o que carrega, e chegar em outro. Quem sai
/// some para os que ficam pelo mesmo caminho do personagem do jogador que sai do jogo (<see cref="PlayerAway"/>); quem volta retoma o
/// próprio corpo. Pessoa e moeda se conservam: o que sai de um lado é o que entra no outro, e no meio está na cápsula.</summary>
public static partial class Crossing
{
    public const string SourceSystem = "Multiverse";

    /// <summary>#691 com #1191: ninguém parte no ar. Se um impacto ainda o move, o que o trajeto lhe reservava vale agora, inclusive a morte. Falso: morreu aqui, e não há quem parta.</summary>
    public static bool Ready(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.IsAlive) Impacts.CutShort(world, ctx, npc);
        return npc.IsAlive;
    }

    /// <summary>Tira <paramref name="npc"/> deste universo. A cápsula fica também aqui (<see cref="AbsentPerson.InTransit"/>) até
    /// <see cref="Settle"/>: se a chegada nunca for registrada, <see cref="Undo"/> o devolve.</summary>
    /// <param name="request">O pedido que o leva, se veio de uma passagem em etapas (#1166): ela marca o chão e arrasta o que está em volta.</param>
    public static TravelerCapsule Leave(WorldState world, TickContext ctx, Npc npc, ulong toSeed, CrossingRequest? request = null)
    {
        if (!Ready(world, ctx, npc)) throw new InvalidOperationException("Multiverse: só quem está vivo e presente atravessa");
        CourtCustody.Vanished(world, ctx, npc); // #165: a cela fica vazia, e a corte sabe
        Alterations.Leaving(world, ctx, npc.Id); // #1173: o que trouxe e deixa aqui
        PowerMobility.StepDown(world, ctx, npc); // #984: a volta é para a célula de onde saiu: que ela não seja um telhado
        bool inAddedRoom = PowerMobility.InAddedRoom(world, npc); // antes de ir: sair larga a planta em que o motor o pôs
        var state = world.TouchMultiverse();
        string crossing = string.Create(CultureInfo.InvariantCulture, $"{world.Seed:x}-{state.TakeCrossingNumber()}");
        var link = state.LinkOf(npc.Id);
        var carrier = world.CarrierOf(npc.Id);
        var powers = PowersOf(world, npc.Id);
        bool counted = Hands.OwnerOf(world, npc) != Hands.Work; // o material de obra saiu da conta ao ser pego
        if (!npc.IsCarrying && Hands.Take(world, npc) is { Quantity: > 0 } held) npc.PickUp(new ResourceType(held.ResourceId), held.Quantity, held.Quantity); // vai no corpo, qualquer que seja o inventário daqui (#176)
        var capsule = new TravelerCapsule(crossing, link?.HomeSeed ?? world.Seed, link?.Home ?? npc.Id, world.Seed, npc.Id, world.PeriodId,
            world.CurrentDate.TotalMilliseconds, npc.Wallet.Amount, TravelerBody.Leaving(world, npc), MemoriesOf(world, npc.Id), BondsOf(world, npc.Id), PowerAbsence.Leaving(world, npc.Id),
            link is null ? state.Lineage : link.HomeLineage, state.Lineage, link?.SplitAt, powers, state.Rules.Words, state.WaitingOf(npc.Id),
            PassageGround.Depart(world, ctx, npc, request, toSeed), LostInTime.Is(world, npc.Id) ? true : null, FaithMechanic.Pack(world, npc.Id),
            Strangers.Of(world, npc) ?? link?.Stranger, TravelPack.Take(world, npc), Signatures.Pack(world, npc.Id));

        var coin = npc.Wallet;
        if (coin.Amount > 0 && npc.TryDebitWallet(coin).IsSuccess) world.BurnCirculatingMoney(ctx, coin, "multiverse-departure");
        if (npc.TakeCarried() is { Quantity: > 0 } carried && counted) world.RecordResourceConsumed(new ResourceType(carried.ResourceId), carried.Quantity);
        foreach (var kept in carrier?.DimensionalPocket ?? []) world.RecordResourceConsumed(new ResourceType(kept.ResourceId), kept.Quantity);
        if (carrier?.DimensionalPocket is not null) world.UpsertExtraordinaryCarrier(carrier with { DimensionalPocket = null });
        npc.SetWardrobe(null);
        if (npc.Reproduction is { Pregnancy: not null } expecting) // a gestação vai com ela
        {
            npc.ClearPregnancy();
            npc.SetReproduction(expecting with { Pregnancy = null });
        }

        Passages.Drop(world, npc.Id); // #1166: levado no meio dela, não a retoma quando voltar; só quem sai do jogo a deixa esperando
        LifeOffers.Left(world, ctx, npc); // #955: quem propôs, ou quem ia responder, fica para trás
        PlayerAway.Leave(world, ctx, npc);
        state.CameBack(npc.Id); // uma ausência antiga da mesma pessoa já não diz nada
        state.Left(new AbsentPerson(npc.Id, crossing, toSeed, capsule.LeftAtMs, capsule.Coin, capsule, inAddedRoom));
        ctx.LogEvent(WorldEventKind.TravelerDeparted, $"{npc.Id.Value}|{crossing}", sourceSystem: SourceSystem);
        return capsule;
    }

    /// <summary>A chegada está registrada fora daqui: o que era "em trânsito" deixa de estar nas contas deste universo.</summary>
    public static void Settle(WorldState world, string crossingId) => world.TouchMultiverse().Settle(crossingId);

    /// <summary>#691: como <see cref="Leave"/>, sem destino ainda: ele passa já, e o hospedeiro diz na virada do dia aonde chega (<see cref="AbsentPerson.Bound"/>).</summary>
    public static void LeaveBound(WorldState world, TickContext ctx, Npc npc, CrossingRequest request)
    {
        Leave(world, ctx, npc, 0, request);
        world.TouchMultiverse().Bind(npc.Id, request);
    }

    /// <summary>A travessia nunca chegou (queda no meio): a pessoa volta a si onde estava.</summary>
    public static Npc Undo(WorldState world, TickContext ctx, AbsentPerson absent)
    {
        var capsule = absent.InTransit ?? throw new InvalidOperationException("travessia já registrada");
        PassageGround.PutBack(world, ctx, capsule);
        return Resume(world, ctx, capsule with { Passage = null }, world.FindNpc(absent.Home)!, []);
    }

    /// <summary>Põe a pessoa neste universo. Quem já teve um corpo aqui (é daqui, ou já esteve) o retoma; senão ganha identidade nova, e
    /// se a mesma pessoa vive aqui os dois coexistem, ligados pelo vínculo. A cópia que uma linha fez de um visitante tem a mesma casa que
    /// ele, mas não o corpo: esse espera o original.</summary>
    /// <param name="lost">Recebe o que ela levava, no corpo ou na cabeça, e não existe aqui.</param>
    /// <param name="crowd">Quem mais chega neste instante: o que é igual para todos se conta uma vez só. Nulo = chega só.</param>
    public static Npc Arrive(WorldState world, TickContext ctx, TravelerCapsule capsule, List<LeftBehind>? lost = null, ArrivalSpot.StreetCrowd? crowd = null)
    {
        lost ??= [];
        var state = world.TouchMultiverse();
        if (crowd is null) Prune(world, state);
        NpcId? known = capsule.HomeSeed == world.Seed && capsule.SplitAt is null ? capsule.Home
            : state.Travelers.LastOrDefault(t => t.HomeSeed == capsule.HomeSeed && t.Home == capsule.Home && t.SplitAt == capsule.SplitAt && world.FindNpc(t.Body) is { IsAway: true, DeathDate: null })?.Body;
        if (known is { } id && world.FindNpc(id) is { IsAway: true, DeathDate: null } own)
        {
            var back = Back(world, ctx, capsule, own, lost);
            if (crowd is null) LivingWorld.Simulation.Population.Family.ChildCare.Regroup(world, [back], ctx.CurrentTick);
            crowd?.Add(back);
            return back;
        }

        var samePerson = SamePerson(world, capsule);
        var body = TravelerBody.Rebuild(world, capsule, world.NextNpcIdAndAdvance(), null, samePerson, lost, out var waiting);
        body.MoveTo(PassageGround.SpotFor(world, ctx, body, capsule, crowd), ctx.CurrentTick);
        world.AddNpc(body);
        var origin = capsule.Stranger is { } born ? born with { Npc = body.Id.Value, FoundEvent = 0 } : null; // #1040: o achado foi noutro mundo
        if (origin is not null && world.CosmosRules is not null) (world.SkyBook().Strangers ??= []).Add(origin);
        crowd?.Add(body);
        foreach (var bond in capsule.Bonds)
            if (samePerson(bond.To.Value) is { } to)
                world.ImportRelationship(new RelationshipKey(body.Id, new NpcId(to)), Moved(bond.Feeling, world, capsule));
        Remember(world, capsule, body, samePerson, []); // corpo novo: nada lembra ainda
        body.MarkArrived(ctx.CurrentTick);
        Settled(world, ctx, body, capsule, null, lost);

        NpcId? counterpart = Counterpart(world, capsule);
        bool atHome = capsule.HomeSeed == world.Seed && capsule.SplitAt is null;
        if (atHome) state.CameBack(capsule.Home); // o corpo de casa foi retomado sem ele: a ausência acabou aqui, e ele é, daqui em diante, este corpo
        state.Arrived(new TravelerLink(body.Id, capsule.CrossingId, capsule.HomeSeed, atHome ? body.Id : capsule.Home, world.CurrentDate.TotalMilliseconds, counterpart, capsule.HomeLineage, capsule.SplitAt,
            world.CosmosRules is null ? origin : null, capsule.LeftAtMs));
        state.Awaits(body.Id, waiting);
        PassageGround.Arrive(world, ctx, body, capsule, lost);
        Told(world, ctx, body, capsule, counterpart, lost);
        LostInTime.Lose(world, ctx, body, capsule);
        if (state.LinkOf(body.Id) is { } come && come.HomeSeed != world.Seed) state.Arrived(come with { Spot = PlayerGround.PoseOf(world, body) }); // #1463
        if (capsule.Passage is { } passage) Passages.Land(world, ctx, body, passage);
        SelfMeetings.Arrived(world, ctx, body); // #1453
        return body;
    }

    /// <summary>O corpo de quem já chegou por esta travessia (nulo = ainda não): receber de novo não duplica ninguém. Só o original retoma o
    /// corpo de casa: presente ali e sem ausência aberta, já voltou (presente com ela, alguém o retomou sem ele, e quem chega ganha outro).
    /// De qualquer cópia, só o número da travessia diz.</summary>
    public static NpcId? Here(WorldState world, TravelerCapsule capsule)
    {
        if (world.Multiverse!.Travelers.LastOrDefault(t => t.CrossingId == capsule.CrossingId) is { } link) return link.Body;
        return capsule.HomeSeed == world.Seed && capsule.SplitAt is null && !world.Multiverse.IsAbsent(capsule.Home) && world.FindNpc(capsule.Home) is { IsAway: false, DeathDate: null } home ? home.Id : null;
    }

    private static Npc Resume(WorldState world, TickContext ctx, TravelerCapsule capsule, Npc own, List<LeftBehind> lost)
    {
        Prune(world, world.TouchMultiverse());
        var back = Back(world, ctx, capsule, own, lost);
        LivingWorld.Simulation.Population.Family.ChildCare.Regroup(world, [back], ctx.CurrentTick);
        return back;
    }

    private static Npc Back(WorldState world, TickContext ctx, TravelerCapsule capsule, Npc own, List<LeftBehind> lost)
    {
        var state = world.TouchMultiverse();
        var samePerson = SamePerson(world, capsule);
        var body = TravelerBody.Rebuild(world, capsule, own.Id, own, samePerson, lost, out var waiting);
        if (own.Wallet.Amount > 0) body.CreditWallet(own.Wallet); // o que lhe coube enquanto esteve fora
        if (own.AwaySinceMs is { } since) LivingWorld.Simulation.Population.Family.ServiceSystem.SkipAway(body, ctx.CurrentTick, world.CurrentDate.TotalMilliseconds - since);
        bool outdoors = PowerMobility.LeftOutdoors(world, own, state.Absent.Any(a => a.Home == own.Id && a.InAddedRoom));
        world.ReplaceAwayNpc(body);
        if (outdoors) PowerMobility.ToTheStreet(world, ctx, body);
        if (capsule.Passage is not null) PassageGround.MakeRoom(world, ctx, body);
        Remember(world, capsule, body, samePerson, MemoriesOf(world, body.Id).SelectMany(m => new[] { (m.FromSeed, m.FromId), (world.Seed, m.Memory.Id) }).ToHashSet());
        Settled(world, ctx, body, capsule, own, lost);
        state.CameBack(own.Id);
        if (state.LinkOf(own.Id) is { } link) state.Arrived(link with { CrossingId = capsule.CrossingId, ArrivedAtMs = world.CurrentDate.TotalMilliseconds, LeftAtMs = capsule.LeftAtMs });
        state.Awaits(own.Id, waiting);
        PassageGround.Arrive(world, ctx, body, capsule, lost);
        Told(world, ctx, body, capsule, state.LinkOf(own.Id)?.Counterpart, lost);
        LateReturn.Apply(world, ctx, body, LateReturn.ByPlayer);
        body.Reappear();
        LostInTime.Lose(world, ctx, body, capsule);
        if (state.LinkOf(body.Id) is { } come && come.HomeSeed != world.Seed) state.Arrived(come with { Spot = PlayerGround.PoseOf(world, body) }); // #1463
        if (capsule.Passage is { } passage) Passages.Land(world, ctx, body, passage);
        SelfMeetings.Arrived(world, ctx, body); // #1453
        return body;
    }

    /// <summary>O que vale para qualquer chegada: dinheiro e carga entram nas contas daqui, e o corpo volta a ser simulado.</summary>
    private static void Settled(WorldState world, TickContext ctx, Npc body, TravelerCapsule capsule, Npc? own, List<LeftBehind> lost)
    {
        if (capsule.Coin > 0)
        {
            world.Mint(ctx, new Money(capsule.Coin), "multiverse-arrival");
            body.CreditWallet(new Money(capsule.Coin));
        }
        if (body.TakeCarried() is { Quantity: > 0 } load)
        {
            var resource = new ResourceType(load.ResourceId);
            world.RecordResourceProduced(resource, load.Quantity);
            if (!Hands.PickUp(world, body, resource, load.Quantity, load.Quantity).IsSuccess) body.PickUp(resource, load.Quantity, load.Quantity);
        }
        TravelPack.Give(world, body, capsule, lost); // #1031
        if (capsule.HomeSeed != Guardians.HomeSeed) Signatures.Arrive(world, ctx, body, capsule); // #1172; o agente do guardião (#1174) não é de universo nenhum
        Powers(world, ctx, capsule, body, own, lost);
        if (capsule.HomeSeed != world.Seed) Alterations.Arrived(world, body.Id); // #1173
        body.ConfigureNeedDecay(world.NeedsRules, ctx.CurrentTick);
        HomeLife.Seed(world, body);
        FaithMechanic.Unpack(world, body.Id, capsule.Faith);
        MortalitySystem.CoverUntilNextSweep(world, ctx, body);
        NpcWakeScheduler.ScheduleWake(world, ctx, body.Id.Value, ctx.CurrentTick + 1);
        if (body.Reproduction?.Pregnancy is { } pregnancy)
            NatalitySystem.ExpectFrom(ctx, body, pregnancy, Math.Max(ctx.CurrentTick + 1, pregnancy.EndTick));
    }

    /// <summary>O que o corpo leva do poder dele; nulo onde não há poder.</summary>
    private static CapsulePowers? PowersOf(WorldState world, NpcId id)
    {
        if (world.Extraordinary is not { Enabled: true } laws) return null;
        return new CapsulePowers(PowerArtifacts.Pack(world, id), [.. laws.Descriptors.Select(d => d.Id)], [.. (laws.Origins?.Artifacts ?? []).Select(a => a.Id)],
            laws.Origins is null ? null : [.. (world.PowerOrigins?.Doses ?? []).Where(d => d.NpcId == id.Value).Select(d => d with { })], PowerPractices.Find(world, id),
            world.CarrierOf(id)?.Gifts is { Count: > 0 } gifts ? PowerParcel.Pack(world, gifts) : null);
    }

    /// <summary>O poder vai com o corpo, no ponto em que estava, quando as leis daqui o conhecem (o descritor existe no cenário); o que um objeto
    /// dá só vem com o objeto. Os laços sobrenaturais com quem ficou, não. De volta a <paramref name="own"/>, o poder que as leis de lá não
    /// conheciam o esperou aqui.</summary>
    private static void Powers(WorldState world, TickContext ctx, TravelerCapsule capsule, Npc body, Npc? own, List<LeftBehind> lost)
    {
        if (capsule.Powers?.Gifts is { } brought) PowerParcel.Bring(world, brought); // #1368: o poder dado é da pessoa, não das leis de onde ela veio
        if (!world.Extraordinary.Enabled)
        {
            Lost([]);
            PowerWeakness.Release(body, capsule.Carrier); // #1155
            Pocket(world, capsule, false, lost);
            return;
        }
        long now = world.CurrentDate.TotalMilliseconds, away = now - capsule.LeftAtMs, waitedMs = own?.AwaySinceMs is { } since ? now - since : 0;
        if (own is not null) PowerAbsence.KeepDoses(world, own, waitedMs);
        PowerAbsence.BringDoses(world, body.Id, capsule.Powers?.Doses, away);
        PowerPractices.Bring(world, body.Id, capsule.Powers?.Practice);
        var (waited, left) = PowerArtifacts.Unpack(world, ctx, body, capsule.Powers?.Objects ?? [], capsule.Powers?.KnownObjects ?? []);
        var home = own is null ? null : world.CarrierOf(own.Id);
        var powers = (capsule.Carrier?.PowerIds ?? []).Where(id => world.Extraordinary.Descriptors.Any(d => d.Id == id))
            .Union(waited, StringComparer.Ordinal).Union((home?.PowerIds ?? []).Except(capsule.Powers?.KnownPowers ?? [], StringComparer.Ordinal), StringComparer.Ordinal).ToList();
        List<string>? gifts = (capsule.Carrier?.Gifts ?? home?.Gifts) is null ? null
            : [.. (capsule.Carrier?.Gifts ?? []).Union(home?.Gifts ?? [], StringComparer.Ordinal).Where(id => powers.Contains(id, StringComparer.Ordinal))];
        if (gifts is not null) powers = PowerCompany.Whole(world, powers, gifts);
        Lost(powers.Except(left, StringComparer.Ordinal));
        if (powers.Count == 0)
        {
            PowerWeakness.Release(body, capsule.Carrier); // #1155
            Pocket(world, capsule, false, lost);
            if ((capsule.Carrier ?? home) is { } had) PowerPractices.Keep(world, body.Id, had); // aqui ninguém conhece o poder dele, e ele não desaprende
            if (home is not null) world.RemoveExtraordinaryCarrier(body.Id); // perdeu lá o que tinha
            return;
        }
        var carried = capsule.Carrier ?? home! with { Runtime = home!.Runtime is { Weakened: not null } runtime ? runtime with { Weakened = null } : home.Runtime }; // #1155: o corpo já voltou sem o efeito
        var pocket = Pocket(world, capsule, true, lost);
        foreach (var kept in pocket ?? []) world.RecordResourceProduced(new ResourceType(kept.ResourceId), kept.Quantity);
        PowerAbsence.Arrive(world, ctx, body, PowerPractices.Recall(world, carried with
        {
            CarrierId = body.Id,
            PowerIds = powers,
            DimensionalPocket = pocket,
            DimensionalPortals = null,
            ForgottenFactIds = null,
            ImplantedFactIds = null,
            BondPartnerId = null,
            PossessedBy = null,
            BodySwapPartner = null,
            ImpersonatingId = null,
            LuckCurseAmount = 0,
            LuckCurseUntilTick = 0,
            Gifts = gifts,
        }), capsule.Carrier is null ? waitedMs : away);
        foreach (string power in left) ExtraordinaryStateSystem.Lose(world, ctx, body, power, "artifact:ficou"); // o objeto não existe aqui

        void Lost(IEnumerable<string> kept) => lost.AddRange((capsule.Carrier?.PowerIds ?? []).Where(id => !PowerCatalogData.Embedded.ComesAlong(id)).Except(kept, StringComparer.Ordinal)
            .Select(id => new LeftBehind(LeftBehind.Power, 0, PowerCatalog.NameOf(id))));
    }

    /// <summary>O que o viajante guardava fora do mundo, nos recursos daqui; sem poder que o guarde (<paramref name="holds"/>) ou sem par, fica para trás.</summary>
    private static List<DimensionalPocketEntry>? Pocket(WorldState world, TravelerCapsule capsule, bool holds, List<LeftBehind> lost)
    {
        if (capsule.Carrier?.DimensionalPocket is not { } kept) return null;
        bool sameWords = TravelerBody.SameWords(world, capsule);
        if (holds && sameWords) return [.. kept];
        var words = sameWords ? null : WordTranslation.Between(capsule, world.Multiverse?.Rules.Words);
        var here = new SortedDictionary<int, long>();
        foreach (var (resource, quantity) in kept)
            if (!holds || words is null) lost.Add(new LeftBehind(LeftBehind.Resource, resource, words?.NameOfResource(resource), quantity));
            else if (TravelerBody.ResourceHere(words, world, resource, quantity, lost) is { } id) here[id] = here.GetValueOrDefault(id) + quantity;
        return here.Count == 0 ? null : [.. here.Select(r => new DimensionalPocketEntry(r.Key, r.Value))];
    }

    /// <summary>De onde veio uma lembrança que já se apagou não interessa mais. Chegar só acrescenta lembranças: para quem chega junto, uma vez basta.</summary>
    private static void Prune(WorldState world, MultiverseState state)
    {
        if (state.Recollections is { Count: > 0 }) state.Forgot(world.CanonicalMemories.Concat(world.VolatileMemories).Select(m => m.Id).ToHashSet());
    }

    /// <summary>Uma pessoa só tem uma memória: ficam as que o corpo daqui já tinha (<paramref name="had"/>) e entram as que ele ainda não tem.</summary>
    private static void Remember(WorldState world, TravelerCapsule capsule, Npc body, Func<long, long?> samePerson, HashSet<(ulong Seed, long Id)> had)
    {
        var state = world.TouchMultiverse();
        long hours = WorldMillis.ToHourFloor(world.CurrentDate.TotalMilliseconds - capsule.LeftAtMs);
        bool sameMap = TravelerBody.SameMap(world, capsule);
        NpcId? Who(NpcId id) => id == capsule.FromBody ? body.Id : samePerson(id.Value) is { } same ? new NpcId(same) : null;
        foreach (var (memory, lasting, fromSeed, fromId) in capsule.Memories)
        {
            if (had.Contains((fromSeed, fromId))) continue;
            var subject = memory.Subject is { } about ? Who(about) : null;
            bool means = TravelerBody.MeansTheSame(memory.Kind ?? KnowledgeKind.None, sameMap, memory.Subject is null || subject is not null);
            long id = world.ImportMemory(memory with
            {
                OwnerId = body.Id,
                OriginTick = memory.OriginTick + hours,
                Participants = memory.Participants.Select(Who).OfType<NpcId>().ToList(),
                Kind = means ? memory.Kind : null,
                Subject = subject,
            }, lasting);
            if (fromSeed != world.Seed || fromId != id) state.Recalled(new Recollection(id, fromSeed, fromId));
        }
    }

    private static List<CapsuleMemory> MemoriesOf(WorldState world, NpcId id)
    {
        var lived = (world.Multiverse?.Recollections ?? []).ToDictionary(r => r.Memory);
        CapsuleMemory Of(NpcMemory m, bool lasting) => lived.TryGetValue(m.Id, out var there) ? new(m, lasting, there.FromSeed, there.FromId) : new(m, lasting, LineOf(m), m.Id);
        // #934: o que ele viveu antes de esta linha se separar é da linha de cima, com o mesmo número lá
        ulong LineOf(NpcMemory m) => UniverseLineage.LineOf(world.Seed, world.Multiverse?.Lineage,
            step => step.FirstMemory is { } first ? m.Id < first : m.OriginTick * WorldMillis.PerHour < step.DivergeMs);
        return [.. world.CanonicalMemories.Where(m => m.OwnerId == id).Select(m => Of(m, true)), .. world.VolatileMemories.Where(m => m.OwnerId == id).Select(m => Of(m, false))];
    }

    private static List<CapsuleBond> BondsOf(WorldState world, NpcId id) =>
    [
        .. world.RelationshipTargetsOf(id).Select(world.FindNpc).OfType<Npc>().Select(other => new CapsuleBond(other.Id, other.Name,
            other.BirthDate.TotalMilliseconds, world.GetOrCreateRelationship(new RelationshipKey(id, other.Id), 0))),
    ];

    private static Relationship Moved(Relationship feeling, WorldState world, TravelerCapsule capsule)
    {
        var node = JsonSerializer.SerializeToNode(feeling, WorldSnapshot.SnapshotJsonOptions)!.AsObject();
        return TravelerBody.Shift(node, world.CurrentDate.TotalMilliseconds - capsule.LeftAtMs, world.Calendar).Deserialize<Relationship>(WorldSnapshot.SnapshotJsonOptions)!;
    }

    /// <summary>De quem o viajante fala quando cita um id: a mesma pessoa aqui, se as duas linhas têm história comum e ela já existia
    /// quando se separaram. Quem ele conhece por laço é conferido pelo nome e pelo nascimento.</summary>
    private static Func<long, long?> SamePerson(WorldState world, TravelerCapsule capsule)
    {
        if (capsule.FromSeed == world.Seed) return id => id;
        if (UniverseLineage.SharedUntilMs(world.Seed, world.Multiverse?.Lineage, capsule.FromSeed, capsule.FromLineage) is not { } until) return _ => null;
        var bonds = capsule.Bonds.ToDictionary(b => b.To.Value);
        return id => world.FindNpc(new NpcId(id)) is { } here && here.BirthDate.TotalMilliseconds <= until
            && (!bonds.TryGetValue(id, out var bond) || (bond.Name == here.Name && bond.BornMs == here.BirthDate.TotalMilliseconds)) ? id : null;
    }

    private static NpcId? Counterpart(WorldState world, TravelerCapsule capsule)
    {
        if (UniverseLineage.SharedUntilMs(world.Seed, world.Multiverse?.Lineage, capsule.HomeSeed, capsule.HomeLineage) is not { } until) return null;
        return world.FindNpc(capsule.Home) is { DeathDate: null } here && here.BirthDate.TotalMilliseconds <= until ? here.Id : null;
    }

    /// <summary>O fato da chegada; onde os catálogos se correspondem, com o que ficou para trás.</summary>
    private static void Told(WorldState world, TickContext ctx, Npc body, TravelerCapsule capsule, NpcId? counterpart, List<LeftBehind> lost) =>
        ctx.LogEvent(WorldEventKind.TravelerArrived, string.Create(CultureInfo.InvariantCulture,
            $"{body.Id.Value}|{capsule.CrossingId}|{counterpart?.Value ?? -1}|{capsule.Coin}{(lost.Count > 0 && WordTranslation.Between(capsule, world.Multiverse!.Rules.Words) is not null ? "|" + WordTranslation.Log(lost) : "")}"), sourceSystem: SourceSystem);
}
