using LivingWorld.Api.World;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: a incursão (#691, ADR-0069). A cada virada de dia o registro recebe o que se fez com a fronteira e diz ao mundo em que etapa ela
// está; no prazo, o universo de fundo vive o que deve e os dois lados sofrem o mesmo desfecho. Nunca se simulam dois mundos por tick.
public sealed partial class MultiverseService
{
    public const string NoIncursionsError = "Multiverse.Incursions: este mundo não liga o bloco no cenário";
    private string? _colliding;

    private IncursionRules RulesHere() => IncursionActs.RulesOf(_host.Current) ?? IncursionRules.Default;

    /// <summary>A virada do dia de um universo, na conta das colisões.</summary>
    private void Collide(Place place)
    {
        var (registry, id, world, _, save) = place;
        if (IncursionActs.RulesOf(world) is not { } rules && registry.Incursions is null) return;
        if (registry.Find(id) is not { Ended: null } here) return;
        rules = IncursionActs.RulesOf(world) ?? IncursionRules.Default;
        var book = registry.UseIncursions();
        long dayMs = DayMs(world), elapsed = world.CurrentDate.TotalMilliseconds - here.OffsetMs;
        bool open = ReferenceEquals(world, _host.Current), changed = false;

        if (world.Multiverse!.Deeds is { Count: > 0 })
            foreach (var deed in world.TouchMultiverse().TakeDeeds()) changed |= Weigh(place, book, rules, deed, elapsed);
        if (open)
        {
            book.Catch(registry, rules, (long)world.Calendar.HoursPerYear * WorldMillis.PerHour);
            if (book.Yielding(registry, id, rules.Threshold) is { } other && book.Blamed(id, other.Id) is { } blamed && rules.CauseOf(blamed) is { } cause)
            {
                book.Start(registry, rules, id, other.Id, cause, elapsed, dayMs, force: 0);
                changed = true;
            }
        }
        foreach (var record in book.Records.Where(r => !r.Over && (open || r.Involves(id))).ToArray()) changed |= Advance(registry, book, rules, record, elapsed, dayMs);
        foreach (var record in book.Records.Where(r => r.Involves(id)).ToArray()) changed |= Reflect(place, book, rules, record);
        if (changed)
        {
            save();
            Persist(registry);
        }
        if (open && book.Records.FirstOrDefault(r => !r.Over && r.DeadlineElapsedMs <= registry.ElapsedMs) is { } due) CallCollision(due.Id);
    }

    /// <summary>Leva um ato do mundo ao registro. Verdadeiro se ele precisa ser gravado já (o desgaste de um dia pode esperar o próximo save).</summary>
    private static bool Weigh(Place place, IncursionBook book, IncursionRules rules, IncursionDeed deed, long elapsed)
    {
        var (registry, id, world, ctx, _) = place;
        var record = deed.IncursionId is { } about ? book.Find(about) : null;
        switch (deed.Kind)
        {
            case IncursionDeedKind.Wear:
                book.WearOut(registry, id, deed.CauseId!, deed.Amount);
                if (deed.AlsoSeed is { } seed && registry.Universes.FirstOrDefault(u => u.Seed == seed && u.Id != id) is { } also) book.WearOut(registry, also.Id, deed.CauseId!, deed.Amount);
                return false;
            case IncursionDeedKind.Tear:
                var npc = deed.Npc is { } who ? world.FindNpc(who) : null;
                if (book.OngoingOf(id) is { } running) // já havia uma: quem rasga de novo a aperta
                    book.Put(running with { Force = running.Force + deed.Amount });
                else if (rules.CauseOf(deed.CauseId!) is { } cause && (Partner(registry, book, id, deed.AlsoSeed) is { } other))
                    book.Start(registry, rules, id, other.Id, cause, elapsed, DayMs(world), deed.Amount, id, npc?.Id, npc?.Name, SpotOf(world, cause, npc));
                else if (npc is { IsAlive: true }) CrossingRoll.Fizzle(world, ctx, npc); // rasgou para lugar nenhum
                return true;
            case IncursionDeedKind.Mend when record is { Over: false }:
                book.Put(record with { Mended = record.Mended + deed.Amount });
                registry.Append("incursion.mended", [record.A.Universe, record.B.Universe], $"{record.Id}|{(deed.Npc is { } by ? world.FindNpc(by)?.Name : null)}", causeId: record.JournalId);
                return true;
            case IncursionDeedKind.Study when record is { Over: false }:
                book.Put(record with { Studied = Math.Min(rules.Relief.StudyMax, record.Studied + deed.Amount) });
                return false;
            case IncursionDeedKind.CauseGone when record is { Over: false, CauseGone: false }:
                book.Put(record with { CauseGone = true });
                registry.Append("incursion.causeGone", [record.A.Universe, record.B.Universe], $"{record.Id}|{record.CauseId}", causeId: record.JournalId);
                return true;
            default:
                return false;
        }
    }

    private static UniverseRecord? Partner(MultiverseRegistry registry, IncursionBook book, Guid id, ulong? seed) =>
        seed is { } wanted && registry.Universes.FirstOrDefault(u => u.Seed == wanted && u.Id != id && u.Ended is null && book.OngoingOf(u.Id) is null) is { } home ? home : book.Nearest(registry, id);

    private static CellCoord? SpotOf(WorldState world, IncursionCause cause, Npc? npc) => npc?.CurrentLocation
        ?? (cause.Kind == IncursionCauseKind.Machine ? world.Buildings.Where(b => b.BuildingTypeId == cause.BuildingTypeId).OrderBy(b => b.Id.Value).FirstOrDefault()?.Position : null);

    /// <summary>As etapas que viraram entram na história dos dois; sem força que os junte, eles se soltam.</summary>
    private static bool Advance(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, IncursionRecord record, long elapsed, long dayMs)
    {
        elapsed = Math.Max(elapsed, registry.ElapsedMs); // o universo de fundo vive o que já passou: o que ele decide vale a partir de agora
        int stage = record.StageAt(elapsed, dayMs);
        bool changed = record.StagesTold <= stage;
        while (record.StagesTold <= stage)
        {
            registry.Append("incursion.stage", [record.A.Universe, record.B.Universe], $"{record.Id}|{record.Stages[record.StagesTold].Id}", causeId: record.JournalId);
            record = record with { StagesTold = record.StagesTold + 1 };
        }
        book.Put(record);
        if (stage < 0 || record.OutcomeId is not null || record.Grip > rules.CloseBelow || elapsed >= record.DeadlineElapsedMs) return changed;
        book.End(registry, rules, record, rules.Released(overlapping: stage == record.Stages.Count - 1), elapsed);
        return true;
    }

    /// <summary>O mundo passa a sentir a incursão quando a data dele chega ao começo dela, e deixa de sentir quando chega ao fim.</summary>
    private static bool Reflect(Place place, IncursionBook book, IncursionRules rules, IncursionRecord record)
    {
        var (registry, id, world, ctx, _) = place;
        var here = registry.Find(id)!;
        long now = world.CurrentDate.TotalMilliseconds, end = (record.EndedElapsedMs ?? long.MaxValue / 2) + here.OffsetMs;
        var mine = world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id);
        bool changed = false;
        if (mine is null)
        {
            if (now < record.StartElapsedMs + here.OffsetMs || now >= end || registry.Find(record.Other(id)) is not { } other) return false;
            var spot = record.Side(id).Spot is { } known ? IncursionReaction.OnMap(world, known) : IncursionReaction.SpotFor(world, record.Id);
            bool ours = record.CauseUniverse == id;
            mine = new WorldIncursion(record.Id, record.CauseId, rules.CauseOf(record.CauseId)?.Name ?? record.CauseId, other.Seed, other.Name, record.StartElapsedMs + here.OffsetMs, spot, record.Stages,
                CauseHere: ours, CauseNpc: ours ? record.CauseNpc : null);
            world.TouchMultiverse().Reflect(mine);
            var side = new IncursionSide(id, spot);
            record = record.A.Universe == id ? record with { A = side } : record with { B = side };
            if (record.SharedOrigin) record = record.A.Universe == id ? record with { B = record.B with { Spot = record.B.Spot ?? spot } } : record with { A = record.A with { Spot = record.A.Spot ?? spot } };
            book.Put(record);
            changed = true;
        }
        if (mine.Over || now < end) return changed;
        IncursionSystem.Finish(world, ctx, rules, mine, OutcomeOf(rules, record));
        return true;
    }

    private static IncursionOutcomeRule OutcomeOf(IncursionRules rules, IncursionRecord record) =>
        rules.Outcomes.FirstOrDefault(o => o.Id == record.OutcomeId) ?? new IncursionOutcomeRule { Id = record.OutcomeId!, Name = record.OutcomeId!, Kind = record.Outcome!.Value };

    /// <summary>Quem está onde os mundos se tocam passa a pé: sem poder, sem rolagem.</summary>
    private static bool OnBreach(MultiverseRegistry registry, WorldState world, Npc npc, Guid to) =>
        IncursionActs.Ongoing(world) is { } rift && registry.Find(to) is { Ended: null } other && other.Seed == rift.OtherSeed
        && rift.RadiusAt(world.CurrentDate.TotalMilliseconds, DayMs(world)) is > 0 and var radius && rift.Covers(npc.CurrentLocation, radius);

    /// <summary>O prazo acabou: o mundo aberto espera nesta virada até os dois lados terem o desfecho.</summary>
    private void CallCollision(string incursionId)
    {
        if (_colliding is not null) return;
        _colliding = incursionId;
        var hold = Hold(waits: true);
        var (job, prior) = (Running, Following);
        _calledAway = true;
        Following = Task.Run(async () =>
        {
            using (hold)
            {
                try
                {
                    await Task.WhenAny(prior); // o que o jogador já tinha pedido vem antes; se falhou, a colisão não espera por isso
                    await job;
                    _calledAway = false;
                    Resolve(incursionId);
                }
                catch (Exception e)
                {
                    lock (_library.Gate) // nada se perdeu: a próxima virada de dia tenta de novo, de onde parou
                        _job = new MultiverseJobView(Guid.NewGuid(), _library.CurrentId, "failed", 0, 0, 0, 0, true, false, false, true, e.Message);
                }
                finally
                {
                    _calledAway = false;
                    _colliding = null;
                }
            }
        });
    }

    private void Resolve(string incursionId)
    {
        lock (_doors)
        {
            MultiverseRegistry registry;
            IncursionRecord record;
            lock (_library.Gate)
            {
                if (Registry() is not { } open || open.Incursions?.Find(incursionId) is not { Over: false } found) return;
                (registry, record) = (open, found);
            }
            foreach (var side in new[] { record.A.Universe, record.B.Universe })
                if (side != registry.ActiveId) PayDebt(registry, side, record.DeadlineElapsedMs);
            lock (_library.Gate)
                if (registry.Incursions!.Find(incursionId) is { Over: false } still) Settle(registry, still); // quem vive ao fundo pode tê-la fechado no caminho
        }
    }

    /// <summary>O universo de fundo vive o que falta até o prazo, em segundo plano, com o andamento à vista. Sem teto: o fim não chega a quem não viveu até ele.</summary>
    private void PayDebt(MultiverseRegistry registry, Guid id, long elapsedMs)
    {
        SnapshotBlocks blocks;
        lock (_library.Gate)
        {
            blocks = _library.ReadBlocks(id) ?? throw new InvalidDataException("este universo não tem instante gravado");
            _library.KeepOpen(id);
        }
        try
        {
            var restored = RestoredWorld.Of(blocks);
            var world = restored.World;
            var sink = new BufferingWorldEventSink();
            MultiverseJobView job;
            lock (_library.Gate)
            {
                _library.AdoptDormant(id, restored);
                if (Recover(registry, world, ContextOf(world, sink))) _library.SaveDormant(id, world, sink);
                long from = world.CurrentDate.TotalMilliseconds, to = (elapsedMs + registry.Find(id)!.OffsetMs) / WorldMillis.PerHour * WorldMillis.PerHour;
                if (to <= from) return;
                job = new MultiverseJobView(Guid.NewGuid(), id, "colliding", from, from, to, 0, false, false, false, false, "");
                (_job, _jobPlayer) = (job, null);
            }
            try
            {
                do _cancel = false; while (!Live(job, world, sink)); // cancelar não adia o fim do mundo
            }
            finally
            {
                lock (_library.Gate) _job = _job! with { Stage = "done", Done = true, Progress = 1, AtMs = world.CurrentDate.TotalMilliseconds };
            }
        }
        finally { _library.KeepOpen(null); }
    }

    private Place Open(MultiverseRegistry registry, Guid id)
    {
        if (id == _library.CurrentId) return new Place(registry, id, _host.Current, _library.ContextOf(_host.Current), () => _library.Save(_host.Current));
        var world = _library.LoadDormant(id);
        var sink = new BufferingWorldEventSink();
        return new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
    }

    private sealed record Conductor(string PlayerId, NpcId Body, bool Own, PossessionMode Mode);

    /// <summary>O desfecho, decidido pela força que sobrou, aplicado aos dois lados. A escolha é gravada antes de qualquer um partir: uma queda no meio recomeça dela, e quem
    /// já passou não passa de novo.</summary>
    private void Settle(MultiverseRegistry registry, IncursionRecord record)
    {
        var (book, rules) = (registry.Incursions!, RulesHere());
        var outcome = record.OutcomeId is null ? rules.AtDeadline(record.Grip, record.SharedOrigin) : OutcomeOf(rules, record);
        long elapsed = Math.Max(record.DeadlineElapsedMs, registry.ElapsedMs);
        if (outcome.Kind is IncursionOutcomeKind.Averted or IncursionOutcomeKind.Scarred)
        {
            book.End(registry, rules, record, outcome, elapsed);
            if (record.Involves(registry.ActiveId)) Reflect(Open(registry, registry.ActiveId), book, rules, book.Find(record.Id)!);
            _library.Save(_host.Current);
            Persist(registry);
            return;
        }
        bool both = outcome.Kind == IncursionOutcomeKind.Annihilated;
        var lost = record.Lost ?? IncursionBook.Weaker(registry, record);
        record = record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, Lost = lost };
        book.Put(record);
        Persist(registry);

        var active = registry.ActiveId;
        Place gone = Open(registry, lost), kept = Open(registry, record.Other(lost));
        bool homeless = active == lost || (both && record.Involves(active)); // o universo aberto acaba: quem joga vai com quem escapa
        Place? refuge = !both ? kept : homeless ? Shelter(registry, record, active == lost ? gone : kept) : null;
        var conductors = !homeless ? [] : _host.Current.AliveNpcIndex.Alive.Where(n => n.ControllerId is not null).OrderBy(n => n.Id.Value)
            .Select(n => new Conductor(n.ControllerId!, n.Id, n.PlayerCharacterOf == n.ControllerId, n.ControlMode ?? PossessionMode.Common)).ToArray();

        IReadOnlyDictionary<NpcId, NpcId> bodies = new Dictionary<NpcId, NpcId>();
        foreach (var place in both ? new[] { gone, kept } : [gone])
        {
            var moved = End(place, record, outcome, rules, refuge);
            if (place.Id == active) bodies = moved;
        }
        if (!both && kept.World.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id) is { Over: false } theirs)
            IncursionSystem.Finish(kept.World, kept.Context, rules, theirs, outcome);
        book.End(registry, rules, record, outcome, elapsed);
        if (refuge is not null && refuge.Id != active) refuge.Save();
        if (!homeless) _library.Save(_host.Current);
        Persist(registry);
        if (homeless) MoveIn(registry, active, refuge!, conductors, bodies);
    }

    /// <summary>Com os dois universos no fim, quem joga ainda tem para onde ir: uma linha aberta do último instante antes de tudo começar.</summary>
    private Place Shelter(MultiverseRegistry registry, IncursionRecord record, Place from)
    {
        long before = record.StartElapsedMs + registry.Find(from.Id)!.OffsetMs - 1;
        var opened = OpenBranch(registry, from.Id, from.World, from.Save, Math.Max(0, before), null, $"refugio-{record.Id}", numbered: false);
        if (!opened.Ok && registry.Universes.FirstOrDefault(u => u.ParentId == from.Id && u.Ended is null && u.DivergeMs <= before) is { } already) return Open(registry, already.Id); // aberta antes de uma queda
        if (!opened.Ok) throw new InvalidDataException(opened.Error);
        var (id, world, _) = opened.Value!;
        var sink = new BufferingWorldEventSink();
        return new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
    }

    /// <summary>Um universo acaba: o povo sente, quem escapa chega ao refúgio, o resto morre com ele, e fica a ficha do que houve. Devolve o corpo de lá e o de cá de quem passou.</summary>
    private IReadOnlyDictionary<NpcId, NpcId> End(Place place, IncursionRecord record, IncursionOutcomeRule outcome, IncursionRules rules, Place? refuge)
    {
        var (registry, id, world, ctx, save) = place;
        if (registry.Find(id) is { Ended: not null }) return new Dictionary<NpcId, NpcId>(); // já acabou, antes de uma queda no meio
        foreach (var crossing in registry.Crossings.Where(c => c.To == id && c.Waiting is not null).ToArray()) // quem vinha a caminho chega a tempo do fim
        {
            Receive(world, ctx, crossing.Waiting!);
            save();
            registry.Arrived(crossing.Id);
        }
        var rift = world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id);
        if (rift is { Over: false }) IncursionSystem.Finish(world, ctx, rules, rift, outcome);
        var families = WorldEnding.Escapees(world, ctx, rift, record.Id, outcome.Escape);
        int population = world.AliveNpcIndex.Alive.Count;
        var bodies = refuge is null ? new Dictionary<NpcId, NpcId>() : Flee(place, refuge, record, families);
        int dead = WorldEnding.Finish(world, ctx, record.Id, outcome);
        registry.End(id, new UniverseEnd(world.CurrentDate.TotalMilliseconds, record.Id, outcome.Id, population, bodies.Count, dead, WorldEnding.Coin(world), WorldEnding.Goods(world)));
        save();
        return bodies;
    }

    /// <summary>As famílias partem e chegam, com a mesma ordem de gravação de uma travessia só: a origem com as cápsulas, o registro com todos a caminho, o destino com os corpos.</summary>
    private Dictionary<NpcId, NpcId> Flee(Place origin, Place refuge, IncursionRecord record, IReadOnlyList<IReadOnlyList<Npc>> families)
    {
        var (registry, from, world, ctx, save) = origin;
        long arrives = refuge.World.CurrentDate.TotalMilliseconds;
        ulong seed = refuge.World.Seed;
        var capsules = new List<IReadOnlyList<TravelerCapsule>>();
        foreach (var family in families) capsules.Add([.. family.Where(n => n.IsAlive).Select(n => Crossing.Leave(world, ctx, n, seed)).ToList()]);
        save();
        foreach (var capsule in capsules.SelectMany(c => c))
            registry.Open(new OpenCrossing(capsule.CrossingId, registry.Universes.FirstOrDefault(u => u.Seed == capsule.HomeSeed)?.Id ?? from, capsule.Home, refuge.Id, capsule, arrives, capsule.SplitAt));
        int people = capsules.Sum(c => c.Count);
        if (people > 0) registry.Append("incursion.refugees", [from, refuge.Id], $"{record.Id}|{people}", [world.CurrentDate.TotalMilliseconds, arrives], record.JournalId);
        Persist(registry);
        var arrived = Crossing.ArriveTogether(refuge.World, refuge.Context, capsules);
        refuge.Save();
        var bodies = new Dictionary<NpcId, NpcId>();
        foreach (var capsule in capsules.SelectMany(c => c))
        {
            Crossing.Settle(world, capsule.CrossingId);
            registry.Arrived(capsule.CrossingId);
            bodies[capsule.FromBody] = arrived[capsule.CrossingId];
        }
        Persist(registry);
        return bodies;
    }

    /// <summary>O universo aberto passa a ser o refúgio, e cada jogador retoma o corpo com que chegou.</summary>
    private void MoveIn(MultiverseRegistry registry, Guid from, Place refuge, IReadOnlyList<Conductor> conductors, IReadOnlyDictionary<NpcId, NpcId> bodies)
    {
        _players.ReleaseBodiesOnOpen();
        _library.Switch(refuge.Id, refuge.World, _host, _clockFor(refuge.World));
        foreach (var player in conductors) // o outro eu dele, conduzido no save, segue a vida
            if (bodies.TryGetValue(player.Body, out var arrived)) _players.Supersede(player.PlayerId, arrived, player.Own);
        _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
        foreach (var player in conductors)
        {
            if (!bodies.TryGetValue(player.Body, out var body)) continue;
            if (player.Own) refuge.World.FindNpc(body)!.MarkPlayerCharacter(player.PlayerId);
            _players.Embody(player.PlayerId, body, player.Mode);
        }
        registry.Append("entered", [from, refuge.Id], "");
        Persist(registry);
    }

    // --- o que se pede de fora ---

    /// <summary>Começa uma incursão. O admin manda (com a causa que quiser, a de ordem por padrão); o jogador rasga com o poder ou o artefato do corpo que conduz.</summary>
    public Outcome<IncursionView> StartIncursion(StartIncursionRequest request, Voyager? voyager = null)
    {
        lock (_library.Gate)
        {
            if (Ready(out var registry, out var refused) is not { } place) return refused;
            var (rules, book) = (RulesHere(), registry!.UseIncursions());
            if (book.OngoingOf(place.Id) is not null) return Outcome<IncursionView>.Refuse(409, "Este universo já está em rota de colisão.");
            if (voyager is { ByOrder: false })
            {
                if (Unfit(place.World, voyager with { ByOrder = true }, out var npc, out int status) is { } unfit) return Outcome<IncursionView>.Refuse(status, unfit);
                if (book.Nearest(registry, place.Id) is null) return Outcome<IncursionView>.Refuse(409, NoPartner);
                var torn = IncursionActs.Tear(place.World, place.Context, npc!);
                if (!torn.IsSuccess) return Outcome<IncursionView>.Refuse(403, torn.Error!);
                if (!torn.Value) return Outcome<IncursionView>.Refuse(409, "O rasgo se desfez em quem o abriu.");
                Collide(place);
            }
            else
            {
                var cause = request.CauseId is { } wanted ? rules.CauseOf(wanted) : rules.Causes.FirstOrDefault(c => c.Kind == IncursionCauseKind.Order);
                if (cause is null) return Outcome<IncursionView>.Refuse(404, "causeId: causa que este mundo não declara");
                if (request.Force is { } force && !(force is > 0 and <= 5)) return Outcome<IncursionView>.Refuse(400, "force: maior que 0, até 5");
                var other = request.UniverseId is { } id ? registry.Find(id) : book.Nearest(registry, place.Id);
                if (request.UniverseId is not null && other is null) return Outcome<IncursionView>.Refuse(404, "universeId: universo desconhecido");
                if (other is null || other.Id == place.Id || other.Ended is not null || book.OngoingOf(other.Id) is not null) return Outcome<IncursionView>.Refuse(409, NoPartner);
                book.Start(registry, rules, place.Id, other.Id, cause, registry.ElapsedMs, DayMs(place.World), request.Force ?? (cause.Force > 0 ? cause.Force : rules.Threshold));
                Collide(place);
                place.Save();
                Persist(registry);
            }
            return book.OngoingOf(place.Id) is { } started ? View(registry, started) : Outcome<IncursionView>.Refuse(409, NoPartner);
        }
    }

    private const string NoPartner = "Não há outro universo livre com que este possa colidir.";

    /// <summary>Tira força de uma incursão. O admin tira o que quiser (tudo, por padrão); o jogador usa o poder ou o remédio do corpo que conduz.</summary>
    public Outcome<IncursionView> MendIncursion(string id, double? amount, Voyager? voyager = null)
    {
        lock (_library.Gate)
        {
            if (Ready(out var registry, out var refused) is not { } place) return refused;
            var book = registry!.UseIncursions();
            if (book.Find(id) is not { } record) return Outcome<IncursionView>.Refuse(404, "incursão desconhecida");
            if (record.Over) return Outcome<IncursionView>.Refuse(409, "Esta incursão já acabou.");
            if (voyager is { ByOrder: false })
            {
                if (Unfit(place.World, voyager with { ByOrder = true }, out var npc, out int status) is { } unfit) return Outcome<IncursionView>.Refuse(status, unfit);
                if (!record.Involves(place.Id)) return Outcome<IncursionView>.Refuse(409, "Esta incursão não é deste universo.");
                var mended = IncursionActs.Mend(place.World, place.Context, npc!);
                if (!mended.IsSuccess) return Outcome<IncursionView>.Refuse(403, mended.Error!);
            }
            else
            {
                if (amount is { } asked && !(asked is > 0 and <= 5)) return Outcome<IncursionView>.Refuse(400, "amount: maior que 0, até 5");
                book.Put(record with { Mended = record.Mended + (amount ?? record.Grip) });
                registry.Append("incursion.mended", [record.A.Universe, record.B.Universe], $"{record.Id}|", causeId: record.JournalId);
            }
            Collide(place);
            place.Save();
            Persist(registry);
            return View(registry, book.Find(id)!);
        }
    }

    /// <summary>Encerra já com o desfecho pedido (só admin, para teste): um que acaba com um universo passa pela mesma colisão do prazo.</summary>
    public Outcome<IncursionView> EndIncursion(string id, string outcomeId)
    {
        lock (_library.Gate)
        {
            if (Ready(out var registry, out var refused) is not { } place) return refused;
            var (rules, book) = (RulesHere(), registry!.UseIncursions());
            if (book.Find(id) is not { } record) return Outcome<IncursionView>.Refuse(404, "incursão desconhecida");
            if (record.Over) return Outcome<IncursionView>.Refuse(409, "Esta incursão já acabou.");
            if (rules.Outcomes.FirstOrDefault(o => o.Id == outcomeId) is not { } outcome) return Outcome<IncursionView>.Refuse(404, "outcomeId: desfecho que este mundo não declara");
            book.Put(record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, DeadlineElapsedMs = registry.ElapsedMs });
            Persist(registry);
            CallCollision(id);
            return View(registry, book.Find(id)!);
        }
    }

    private Place? Ready(out MultiverseRegistry? registry, out Outcome<IncursionView> refused)
    {
        (registry, refused) = (Registry(), default);
        if (registry is null) refused = Outcome<IncursionView>.Refuse(409, OffError);
        else if (IncursionActs.RulesOf(_host.Current) is null) refused = Outcome<IncursionView>.Refuse(409, NoIncursionsError);
        else if (_library.Moving?.Invoke() is { } busy) refused = Outcome<IncursionView>.Refuse(409, busy);
        else if (registry.Find(_library.CurrentId) is { Ended: not null }) refused = Outcome<IncursionView>.Refuse(409, "Este universo já acabou.");
        else return Open(registry, _library.CurrentId);
        return null;
    }

    /// <summary>As incursões, as em curso primeiro. Vazio com o bloco desligado.</summary>
    public IReadOnlyList<IncursionView> Incursions()
    {
        lock (_library.Gate)
            return Registry() is { Incursions: { } book } registry
                ? [.. book.Records.OrderBy(r => r.Over).ThenByDescending(r => r.StartElapsedMs).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => View(registry, r))] : [];
    }

    private IncursionView View(MultiverseRegistry registry, IncursionRecord record)
    {
        var rules = RulesHere();
        long dayMs = DayMs(_host.Current), at = record.EndedElapsedMs ?? registry.ElapsedMs, viewer = registry.Find(registry.ActiveId)?.OffsetMs ?? 0;
        int stage = Math.Max(0, record.StageAt(at, dayMs));
        var now = record.Stages[stage];
        var cause = rules.CauseOf(record.CauseId);
        var ends = record.OutcomeId is null ? rules.AtDeadline(record.Grip, record.SharedOrigin) : null;
        IncursionSide[] sides = [record.A, record.B];
        long stageStart = record.StartElapsedMs;
        var stages = new List<IncursionStageView>();
        for (int i = 0; i < record.Stages.Count; i++)
        {
            stages.Add(new IncursionStageView(record.Stages[i].Id, record.Stages[i].Name, stageStart + viewer, record.Stages[i].Sky, record.Stages[i].Radius));
            stageStart += record.Stages[i].Days * dayMs;
        }
        return new IncursionView(record.Id, [record.A.Universe, record.B.Universe], record.CauseId, record.Over ? "ended" : now.Id,
            Math.Round(Math.Clamp((double)(at - record.StartElapsedMs) / Math.Max(1, record.DeadlineElapsedMs - record.StartElapsedMs), 0, 1), 4),
            [.. sides.Where(s => s.Spot is not null).Select(s => new IncursionContactView(s.Universe, s.Spot!.Value.X, s.Spot.Value.Y, record.Over ? 0 : now.Radius))],
            record.StartElapsedMs + viewer, record.DeadlineElapsedMs + viewer,
            [.. rules.Outcomes.Select(o => new IncursionOutcomeView(o.Id, o.Name, Camel(o.Kind.ToString()), o.Id == ends?.Id))],
            new IncursionCauseView(record.CauseId, cause?.Name ?? record.CauseId, Camel(record.CauseKind.ToString()), record.CauseUniverse, record.CauseNpc?.Value, record.CauseName, record.CauseGone,
                cause?.Goal, cause?.Means, cause?.Weakness, cause?.Clues ?? []),
            stages, Math.Round(record.Grip, 4), Math.Round(record.Mended + record.Studied, 4), record.Over ? 0 : now.Sky, now.Name,
            record.OutcomeId, record.Outcome is { } kind ? Camel(kind.ToString()) : null, record.EndedElapsedMs + viewer, record.Lost);
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
