using System.Diagnostics;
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
        if (Collide(place, out var press))
        {
            place.Save();
            Persist(place.Registry);
        }
        press?.Invoke();
    }

    /// <summary>A mesma conta, sem gravar. Verdadeiro se o mundo e o registro mudaram; <paramref name="press"/> é o que vem depois de gravar (a fatia do dia, a colisão).</summary>
    private bool Collide(Place place, out Action? press)
    {
        press = null;
        var (registry, id, world, _, _) = place;
        if (IncursionActs.RulesOf(world) is not { } rules && registry.Incursions is null) return false;
        if (registry.Find(id) is not { } here) return false;
        if (here.Ended is { } end)
        {
            if (ReferenceEquals(world, _host.Current)) CallCollision(end.IncursionId); // uma queda no fim, ou um save aberto por fora: ninguém joga num universo que acabou
            return false;
        }
        rules = IncursionActs.RulesOf(world) ?? IncursionRules.Default;
        var book = registry.UseIncursions();
        long dayMs = DayMs(world), elapsed = world.CurrentDate.TotalMilliseconds - here.OffsetMs;
        bool open = ReferenceEquals(world, _host.Current), changed = false;

        if (world.Multiverse!.Deeds is { Count: > 0 })
            foreach (var deed in world.TouchMultiverse().TakeDeeds()) changed |= Weigh(place, book, rules, deed, elapsed);
        if (open)
        {
            book.Catch(registry, rules, (long)world.Calendar.HoursPerYear * WorldMillis.PerHour);
            if (book.Yielding(registry, id, rules, dayMs) is { } other && book.Blamed(id, other.Id) is { } blamed && rules.CauseOf(blamed) is { } cause)
            {
                book.Start(registry, rules, id, other.Id, cause, elapsed, dayMs, force: 0);
                changed = true;
            }
        }
        foreach (var record in book.Records.Where(r => !r.Over && (open || r.Involves(id))).ToArray()) changed |= Advance(registry, book, rules, record, elapsed, dayMs);
        foreach (var record in book.Records.Where(r => r.Involves(id)).ToArray()) changed |= Reflect(place, book, rules, record);
        if (open) press = () => Press(registry, book, rules, dayMs);
        return changed;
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
                else if (rules.CauseOf(deed.CauseId!) is { } cause && (Partner(place, book, rules, deed.AlsoSeed) is { } other))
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

    private static UniverseRecord? Partner(Place place, IncursionBook book, IncursionRules rules, ulong? seed) =>
        seed is { } wanted && place.Registry.Universes.FirstOrDefault(u => u.Seed == wanted && u.Id != place.Id && u.Ended is null && book.OngoingOf(u.Id) is null) is { } home
            ? home : book.Nearest(place.Registry, place.Id, rules, DayMs(place.World));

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
            long turned = record.StartElapsedMs + IncursionTimes.StartOf(record.Stages, record.StagesTold, dayMs); // a hora em que virou, não a desta conta
            registry.Append("incursion.stage", [record.A.Universe, record.B.Universe], $"{record.Id}|{record.Stages[record.StagesTold].Id}",
                [turned + (registry.Find(record.A.Universe)?.OffsetMs ?? 0), turned + (registry.Find(record.B.Universe)?.OffsetMs ?? 0)], record.JournalId);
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

    /// <summary>O que o prazo pede hoje: quem está parado e deve demais vive a fatia do dia, ao lado do mundo aberto; no prazo, sem dívida demais, é a colisão. Com ela, a colisão
    /// espera mais um dia.</summary>
    private void Press(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs)
    {
        var slices = new List<UniverseSlice>();
        var slice = SliceOf(registry, book, rules, dayMs);
        foreach (var record in book.Records.Where(r => !r.Over).ToArray())
        {
            bool due = record.DeadlineElapsedMs <= registry.ElapsedMs, late = false;
            foreach (var side in new[] { record.A.Universe, record.B.Universe })
                if (side != registry.ActiveId && registry.Find(side) is { Ended: null } parked && IncursionBook.DaysToLive(registry, record, side, rules, dayMs, slice(side)) is > 0 and var days)
                {
                    late = true;
                    slices.Add(new UniverseSlice(side, parked.SimulatedToMs + days * dayMs));
                }
            if (due && late) Postpone(registry, book, record, dayMs);
            else if (due) CallCollision(record.Id);
        }
        if (slices.Count == 0 || Slicing) return;
        CallSlices(registry, slices);
    }

    /// <summary>O tamanho da fatia de cada universo parado. O trabalho do dia é um só: os que devem demais o dividem por igual.</summary>
    private Func<Guid, long> SliceOf(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs)
    {
        int ceiling = _host.Current.Multiverse!.Rules.CatchUpMaxDays;
        int sharing = book.Records.Where(r => !r.Over).Sum(r => new[] { r.A.Universe, r.B.Universe }
            .Count(side => side != registry.ActiveId && registry.Find(side) is { Ended: null } && IncursionBook.DaysToLive(registry, r, side, rules, dayMs, 1) > 0));
        return universe => rules.Debt.SliceDays(_library.Info(universe)?.Population ?? 0, ceiling, sharing);
    }

    private void Postpone(MultiverseRegistry registry, IncursionBook book, IncursionRecord record, long dayMs)
    {
        book.Put(record with { DeadlineElapsedMs = registry.ElapsedMs + dayMs });
        Persist(registry);
    }

    private Task _slicing = Task.CompletedTask;
    private volatile MultiverseJobView? _slice;
    private volatile bool _sliceStop;
    private readonly Dictionary<Guid, long> _sliceTo = []; // até onde a fatia de hoje leva cada universo; só com o portão, e sem quem foi cancelado ou falhou
    private long _sliceDays, _sliceLived; // quantos dias a fatia de hoje pede, e quantas horas já viveu

    private bool Slicing => _turn is not null || !_slicing.IsCompleted;

    /// <summary>Espera a fatia do dia: o que se pede ao registro vem sempre depois dela, nunca no meio (a mesma história em qualquer máquina). Chame sem o portão.</summary>
    private void Quiet()
    {
        if (Monitor.IsEntered(_library.Gate)) return;
        if (_turn is not null)
            lock (_library.Gate) Settle();
        _slicing.Wait();
    }

    /// <summary>O mundo aberto anda mais devagar enquanto a fatia vive ao lado, e nunca trava: cada hora dele dura ao menos a parte do que a fatia ainda deve levar, entre
    /// <see cref="HourMinMs"/> e <see cref="HourMaxMs"/>. Só a última hora do dia espera o que sobrar. Só regula o passo: o que o parado viveu chega ao registro na virada do dia,
    /// seja qual for a máquina.</summary>
    private bool Behind(WorldState world)
    {
        if (!Slicing) return false;
        long hours = world.Calendar.HoursPerDay, total = world.CurrentDate.TotalHours, hour = total % hours;
        if (hour == hours - 1) return true;
        if (_hourOpen == total || _slicing.IsCompleted) return false;
        double spent = Stopwatch.GetElapsedTime(_sliceBegan).TotalMilliseconds, lived = Interlocked.Read(ref _sliceLived) / (double)Math.Max(1, _sliceDays * hours);
        double left = Math.Max(_sliceTookMs, lived > 0 ? spent / lived : 0) - spent;
        if (Stopwatch.GetElapsedTime(_openedAt).TotalMilliseconds < Math.Clamp(left / (hours - 1 - hour), HourMinMs, HourMaxMs)) return true;
        (_hourOpen, _openedAt) = (total, Stopwatch.GetTimestamp());
        return false;
    }

    private const double HourMinMs = 40, HourMaxMs = 160; // quanto uma hora do mundo aberto dura, no mínimo, com uma fatia ao lado: abaixo do que se sente como travada
    private double _sliceTookMs = 2500; // quanto levou a última fatia; a primeira, sem medida, conta como longa
    private long _sliceBegan, _openedAt, _hourOpen;

    /// <summary>O processo caiu no meio de uma fatia: ela é vivida até onde ia, antes da próxima virada, como se nada tivesse acontecido.</summary>
    private void Resume()
    {
        lock (_library.Gate)
        {
            if (Slicing || Registry() is not { Slices: { } slices } registry) return;
            var left = slices.Where(s => s.Universe != registry.ActiveId && registry.Find(s.Universe) is { Ended: null }).ToArray();
            if (left.Length > 0)
            {
                CallSlices(registry, left);
                return;
            }
            registry.Slicing(null); // quem a devia acabou ou é o aberto agora
            Persist(registry);
        }
    }

    /// <summary>O processo vai fechar: a fatia e a colisão em curso acabam antes. Chame sem o portão.</summary>
    private void Finish()
    {
        Quiet();
        if (_colliding is not null) Following.Wait();
        Quiet();
    }

    private static bool LastHour(WorldState world) => world.CurrentDate.TotalHours % world.Calendar.HoursPerDay == world.Calendar.HoursPerDay - 1;

    /// <summary>A fatia de hoje, em segundo plano e com prioridade baixa. O mundo aberto segue; ele só espera quando passa à frente dela (<see cref="SavedWorldLibrary.Waits"/>). Quem
    /// cancela para a de hoje: a de amanhã retoma de onde parou, e a colisão espera o que faltar.</summary>
    private void CallSlices(MultiverseRegistry registry, IReadOnlyList<UniverseSlice> slices)
    {
        long dayMs = DayMs(_host.Current);
        (_sliceLived, _sliceDays) = (0, slices.Sum(s => Math.Max(0, s.ToMs - registry.Find(s.Universe)!.SimulatedToMs) / dayMs));
        registry.Slicing(slices);
        Persist(registry);
        _sliceStop = false;
        _slice = null;
        _sliceTo.Clear();
        foreach (var (universe, to) in slices) _sliceTo[universe] = to;
        (_sliceBegan, _hourOpen) = (_openedAt = Stopwatch.GetTimestamp(), -1);
        _slicing = Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            int lived = 0;
            try
            {
                foreach (var (universe, to) in slices)
                {
                    if (!PayDebt(registry, universe, to, aside: true)) break;
                    lived++;
                }
                lock (_library.Gate) // vivida ou cancelada: nada fica por refazer. Se falhou, ela continua gravada
                {
                    registry.Slicing(null);
                    Persist(registry);
                }
            }
            catch (Exception e) // nada se perdeu: a virada de amanhã tenta de novo, de onde parou
            {
                _log?.LogError(e, "A fatia do universo parado {Universe} falhou", slices[Math.Min(lived, slices.Count - 1)].Universe);
                lock (_library.Gate) _slice = new MultiverseJobView(Guid.NewGuid(), slices[Math.Min(lived, slices.Count - 1)].Universe, "failed", 0, 0, 0, 0, true, false, false, true, e.Message);
            }
            finally
            {
                lock (_library.Gate)
                {
                    foreach (var (universe, _) in slices.Skip(lived)) _sliceTo.Remove(universe);
                    _sliceTookMs = Math.Max(Stopwatch.GetElapsedTime(_sliceBegan).TotalMilliseconds, _sliceTookMs * 0.8); // desce devagar: uma fatia curta não encurta a próxima
                }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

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
                    _log?.LogError(e, "A colisão {Incursion} falhou", incursionId);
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
        Quiet();
        lock (_doors)
        {
            MultiverseRegistry registry;
            IncursionRecord record;
            lock (_library.Gate)
            {
                if (Registry() is not { } open) return;
                var found = open.Incursions?.Find(incursionId);
                if (found is not { Over: false })
                {
                    if (open.Find(open.ActiveId) is { Ended: { } end }) Evacuate(open, end, found);
                    return;
                }
                (registry, record) = (open, found);
            }
            foreach (var side in new[] { record.A.Universe, record.B.Universe })
                if (side != registry.ActiveId && registry.Find(side) is { Ended: null } parked && !PayDebt(registry, side, record.DeadlineElapsedMs + parked.OffsetMs, aside: false))
                {
                    lock (_library.Gate)
                        if (registry.Incursions!.Find(incursionId) is { Over: false } waiting) Postpone(registry, registry.Incursions, waiting, DayMs(_host.Current));
                    return;
                }
            lock (_library.Gate)
                if (registry.Incursions!.Find(incursionId) is { Over: false } still) Settle(registry, still); // quem vive ao fundo pode tê-la fechado no caminho
        }
    }

    /// <summary>Ao abrir um mundo (o processo subiu, ou o menu o carregou): o universo que já acabou leva quem joga para onde a gente dele foi, e o que uma queda deixou pela
    /// metade se cumpre.</summary>
    private void LeaveEnded()
    {
        string? incursion = null;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return;
            if (registry.Find(registry.ActiveId)?.Ended is { } end) incursion = end.IncursionId;
            else if (registry.Incursions?.Records.LastOrDefault(r => r is { Over: true, Riders: not null }) is { } record) Seat(registry, record);
        }
        if (incursion is not null) Resolve(incursion);
    }

    /// <summary>O universo parado vive até <paramref name="toMs"/> (data dele, em horas cheias), fora do portão e com o andamento à vista. Falso se pararam antes: o que foi vivido
    /// está gravado.</summary>
    private bool PayDebt(MultiverseRegistry registry, Guid id, long toMs, bool aside)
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
                long from = world.CurrentDate.TotalMilliseconds, to = toMs / WorldMillis.PerHour * WorldMillis.PerHour;
                if (to <= from) // já vivido, e uma queda impediu o registro de saber
                {
                    registry.Simulated(id, from);
                    Persist(registry);
                    return true;
                }
                job = new MultiverseJobView(Guid.NewGuid(), id, aside ? "catchingUp" : "colliding", from, from, to, 0, false, false, false, false, "");
                if (aside) _slice = job;
                else (_job, _jobPlayer, _cancel) = (job, null, false);
            }
            bool whole = false;
            try
            {
                return whole = Live(job, world, sink, aside);
            }
            finally
            {
                lock (_library.Gate)
                {
                    var last = (aside ? _slice : _job)! with { Stage = whole ? "done" : "cancelled", Done = true, Partial = !whole, AtMs = world.CurrentDate.TotalMilliseconds };
                    if (whole) last = last with { Progress = 1 };
                    if (aside) _slice = last;
                    else _job = last;
                }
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
        var active = registry.ActiveId;
        bool homeless = active == lost || (both && record.Involves(active)); // o universo aberto acaba: quem joga vai com quem escapa
        record = record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, Lost = lost, Riders = homeless ? RidersOf(_host.Current, record.Riders) : null };
        book.Put(record);
        Persist(registry);

        Place gone = Open(registry, lost), kept = Open(registry, record.Other(lost));
        Place? refuge = !both ? kept : homeless ? Shelter(registry, record.Id, record.StartElapsedMs, active == lost ? gone : kept) : null;
        foreach (var place in both ? new[] { gone, kept } : [gone]) End(place, record, outcome, rules, refuge);
        if (!both && kept.World.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id) is { Over: false } theirs)
            IncursionSystem.Finish(kept.World, kept.Context, rules, theirs, outcome);
        book.End(registry, rules, book.Find(record.Id)!, outcome, elapsed);
        if (refuge is not null && refuge.Id != active) refuge.Save();
        if (!homeless) _library.Save(_host.Current);
        Persist(registry);
        if (homeless) MoveIn(registry, active, refuge!, record.Id);
    }

    /// <summary>Quem joga neste mundo: os corpos conduzidos e os personagens de quem não está conduzindo agora. Nulo = ninguém. <paramref name="before"/>: os que uma
    /// tentativa anterior gravou; quem já tinha partido segue nela, e os outros são vistos de novo (depois de uma queda, o dono pode ter voltado).</summary>
    private static IReadOnlyList<IncursionRider>? RidersOf(WorldState world, IReadOnlyList<IncursionRider>? before)
    {
        var riders = (before ?? []).Where(r => r.CrossingId is not null).ToList();
        foreach (var npc in world.Npcs.Where(n => n.DeathDate is null && world.Multiverse?.IsAbsent(n.Id) != true && !riders.Exists(r => r.Body == n.Id)).OrderBy(n => n.Id.Value))
        {
            if (npc.ControllerId is { } player) riders.Add(new IncursionRider(player, npc.Id, npc.PlayerCharacterOf == player, Away: false, npc.ControlMode ?? PossessionMode.Common));
            if (npc.PlayerCharacterOf is { } owner && owner != npc.ControllerId) riders.Add(new IncursionRider(owner, npc.Id, Own: true, npc.IsAway));
        }
        return riders.Count > 0 ? riders : null;
    }

    /// <summary>O universo aberto já tinha acabado (uma queda antes da troca, ou um save dele aberto pelo menu): quem joga vai para onde a gente dele foi.</summary>
    private void Evacuate(MultiverseRegistry registry, UniverseEnd end, IncursionRecord? record)
    {
        var from = registry.ActiveId;
        var refuge = record is { Outcome: not IncursionOutcomeKind.Annihilated } && registry.Find(record.Other(from)) is { Ended: null } other
            ? Open(registry, other.Id) : Shelter(registry, end.IncursionId, record?.StartElapsedMs ?? end.AtMs - registry.Find(from)!.OffsetMs, Open(registry, from));
        MoveIn(registry, from, refuge, end.IncursionId);
    }

    /// <summary>Com os dois universos no fim, quem joga ainda tem para onde ir: uma linha aberta do último instante antes de tudo começar. A seed dela sai da incursão: repetir
    /// depois de uma queda acha a mesma, seja de quem for o instante de onde ela saiu.</summary>
    private Place Shelter(MultiverseRegistry registry, string incursionId, long startElapsedMs, Place from)
    {
        string source = $"refugio-{incursionId}";
        if (registry.Universes.FirstOrDefault(u => u.Ended is null && u.ParentId is { } p && registry.Find(p) is { } mother && u.Seed == UniverseSeed.Branch(mother.Seed, u.DivergeMs, source)) is { } already)
            return Open(registry, already.Id);
        long before = startElapsedMs + registry.Find(from.Id)!.OffsetMs - 1;
        var opened = OpenBranch(registry, from.Id, from.World, from.Save, Math.Max(0, before), null, source, numbered: false);
        if (!opened.Ok) throw new InvalidDataException(opened.Error);
        var (id, world, _) = opened.Value!;
        var sink = new BufferingWorldEventSink();
        return new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
    }

    /// <summary>Um universo acaba: o povo sente, quem escapa chega ao refúgio, o resto morre com ele, e fica a ficha do que houve.</summary>
    private void End(Place place, IncursionRecord record, IncursionOutcomeRule outcome, IncursionRules rules, Place? refuge)
    {
        var (registry, id, world, ctx, save) = place;
        if (registry.Find(id) is { Ended: not null }) return; // já acabou, antes de uma queda no meio
        foreach (var crossing in registry.Crossings.Where(c => c.To == id && c.Waiting is not null).ToArray()) // quem vinha a caminho chega a tempo do fim
        {
            Receive(world, ctx, crossing.Waiting!);
            save();
            registry.Arrived(crossing.Id);
        }
        var rift = world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == record.Id);
        if (rift is { Over: false }) IncursionSystem.Finish(world, ctx, rules, rift, outcome);
        WorldEnding.Recall(world, ctx);
        var families = WorldEnding.Escapees(world, ctx, rift, record.Id, outcome.Escape);
        int population = world.AliveNpcIndex.Alive.Count;
        int escaped = refuge is null ? 0 : Flee(place, refuge, record, families);
        int dead = WorldEnding.Finish(world, ctx, record.Id, outcome);
        registry.End(id, new UniverseEnd(world.CurrentDate.TotalMilliseconds, record.Id, outcome.Id, population, escaped, dead, WorldEnding.Coin(world), WorldEnding.Goods(world)));
        save();
    }

    /// <summary>As famílias partem e chegam, com a mesma ordem de gravação de uma travessia só: a origem com as cápsulas, o registro com todos a caminho, o destino com os corpos. Devolve quantos passaram.</summary>
    private int Flee(Place origin, Place refuge, IncursionRecord record, IReadOnlyList<IReadOnlyList<Npc>> families)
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
        var book = registry.Incursions!;
        if (from == registry.ActiveId && book.Find(record.Id) is { Riders: { } riders } boarding)
            book.Put(boarding with { Riders = [.. riders.Select(r => r.CrossingId is null && capsules.SelectMany(c => c).FirstOrDefault(c => c.FromBody == r.Body) is { } mine ? r with { CrossingId = mine.CrossingId } : r)] });
        if (people > 0) registry.Append("incursion.refugees", [from, refuge.Id], $"{record.Id}|{people}", [world.CurrentDate.TotalMilliseconds, arrives], record.JournalId);
        Persist(registry);
        Crossing.ArriveTogether(refuge.World, refuge.Context, capsules);
        refuge.Save();
        foreach (var capsule in capsules.SelectMany(c => c))
        {
            Crossing.Settle(world, capsule.CrossingId);
            registry.Arrived(capsule.CrossingId);
        }
        Persist(registry);
        return people;
    }

    /// <summary>O universo aberto passa a ser o refúgio, e cada jogador retoma o corpo com que chegou.</summary>
    private void MoveIn(MultiverseRegistry registry, Guid from, Place refuge, string incursionId)
    {
        _library.Switch(refuge.Id, refuge.World, _host, _clockFor(refuge.World));
        registry.Append("entered", [from, refuge.Id], "");
        Persist(registry);
        if (registry.Incursions?.Find(incursionId) is { Riders: not null } record) Seat(registry, record);
        else _players.ReleaseBodiesOnOpen(); // o save pode ter vindo com alguém conduzido
    }

    /// <summary>Cada jogador do universo que acabou é dono do corpo com que chegou ao aberto. Quem está do outro lado o conduz já; o personagem de quem não está sai do mundo e espera
    /// por ele, como no de quem sai do jogo (#63); a vida tomada segue livre. Só então a lista se apaga: uma queda antes disso a cumpre de novo.</summary>
    private void Seat(MultiverseRegistry registry, IncursionRecord record)
    {
        var world = _host.Current;
        var here = record.Riders!.Select(r => (Rider: r, Body: registry.Crossings.FirstOrDefault(c => c.Id == r.CrossingId && c.To == registry.ActiveId)?.Waiting is { } capsule
            ? Receive(world, _library.ContextOf(world), capsule) : world.Multiverse!.Travelers.LastOrDefault(t => t.CrossingId == r.CrossingId)?.Body, Present: _players.Presence.Knows(r.PlayerId))).ToArray();
        if (record.Riders!.Any(r => r.CrossingId is not null) && here.All(h => h.Body is null)) return; // o aberto é outro universo: a lista espera por ele
        foreach (var (rider, body, _) in here)
            if (body is { } arrived) _players.Supersede(rider.PlayerId, arrived, rider.Own); // o outro eu dele, conduzido no save, segue a vida
        _players.ReleaseBodiesOnOpen();
        foreach (var (rider, body, present) in here)
        {
            if (body is not { } arrived || world.FindNpc(arrived) is not { } self) continue;
            if (rider.Own) self.MarkPlayerCharacter(rider.PlayerId);
            if (rider.Own && (rider.Away || !present)) _players.StepOut(rider.PlayerId, arrived);
            else if (present && rider.Mode is { } mode) _players.Embody(rider.PlayerId, arrived, mode);
        }
        _library.Save(world);
        foreach (var rider in record.Riders!.Where(r => r.CrossingId is not null)) registry.Arrived(rider.CrossingId!);
        registry.Incursions!.Seated(record.Id);
        Persist(registry);
    }

    // --- o que se pede de fora ---

    /// <summary>Começa uma incursão. O admin manda (com a causa que quiser, a de ordem por padrão); o jogador rasga com o poder ou o artefato do corpo que conduz.</summary>
    public Outcome<IncursionView> StartIncursion(StartIncursionRequest request, Voyager? voyager = null)
    {
        Quiet();
        lock (_library.Gate)
        {
            if (Ready(out var registry, out var refused) is not { } place) return refused;
            var (rules, book) = (RulesHere(), registry!.UseIncursions());
            if (book.OngoingOf(place.Id) is not null) return Outcome<IncursionView>.Refuse(409, "Este universo já está em rota de colisão.");
            if (voyager is { ByOrder: false })
            {
                if (Unfit(place.World, voyager with { ByOrder = true }, out var npc, out int status) is { } unfit) return Outcome<IncursionView>.Refuse(status, unfit);
                if (book.Nearest(registry, place.Id, rules, DayMs(place.World)) is null) return Outcome<IncursionView>.Refuse(409, NoPartner);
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
                var other = request.UniverseId is { } id ? registry.Find(id) : book.Nearest(registry, place.Id, rules, DayMs(place.World));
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
        Quiet();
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
        Quiet();
        lock (_library.Gate)
        {
            if (Ready(out var registry, out var refused) is not { } place) return refused;
            var (rules, book) = (RulesHere(), registry!.UseIncursions());
            if (book.Find(id) is not { } record) return Outcome<IncursionView>.Refuse(404, "incursão desconhecida");
            if (record.Over) return Outcome<IncursionView>.Refuse(409, "Esta incursão já acabou.");
            if (rules.Outcomes.FirstOrDefault(o => o.Id == outcomeId) is not { } outcome) return Outcome<IncursionView>.Refuse(404, "outcomeId: desfecho que este mundo não declara");
            book.Put(record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, DeadlineElapsedMs = registry.ElapsedMs });
            Persist(registry);
            Press(registry, book, rules, DayMs(place.World));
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
        bool waiting = !record.Over && (record.OutcomeId is not null || record.DeadlineElapsedMs > record.StartElapsedMs + IncursionTimes.LengthMs(record.Stages, dayMs));
        long turn = IncursionBook.TurnFrom(record.DeadlineElapsedMs, viewer, dayMs); // a hora em que ela vem mesmo, não a que o relógio só atravessa; a encerrada por ordem acaba na hora da ordem
        record = record with { DeadlineElapsedMs = record.OutcomeId is not null && record.DeadlineElapsedMs <= at ? Math.Min(turn, at) : turn };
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
            record.OutcomeId, record.Outcome is { } kind ? Camel(kind.ToString()) : null, record.EndedElapsedMs + viewer, record.Lost,
            Waiting: waiting,
            DaysLeft: IncursionBook.DaysLeft(registry, record, rules, dayMs, SliceOf(registry, registry.Incursions!, rules, dayMs)),
            Owing: IncursionBook.Owing(registry, record, rules, dayMs, SliceOf(registry, registry.Incursions!, rules, dayMs), id => _sliceTo.GetValueOrDefault(id)));
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
