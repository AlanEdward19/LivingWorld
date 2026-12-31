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
// está. O fim fica em MultiverseService.Ending.cs. Nunca se simulam dois mundos por tick.
public sealed partial class MultiverseService
{
    public const string NoIncursionsError = "Multiverse.Incursions: este mundo não liga o bloco no cenário";
    private string? _colliding;

    private IncursionRules RulesHere() => IncursionActs.RulesOf(_host.Current) ?? IncursionRules.Default;

    /// <summary>O universo aberto na conta das colisões, fora da virada do dia.</summary>
    private void Collide(Place place, bool keep = false)
    {
        if (Collide(place, out var press) || keep) Keep(place);
        if (press is null || !TurnsDay(place.World)) return; // fora da virada faltam horas para a fatia caber no dia: espera a próxima
        if (_library is { LoopRuns: true, SavesDay: false })
        {
            Defer(place.Registry, press);
            return;
        }
        _library.FinishDailySave(wait: true); // a fatia grava o registro, que não passa à frente do mundo
        press();
    }

    /// <summary>O que um pedido solta numa virada do dia vem quando o save que ele começou entrar no banco, como em <see cref="Attend"/>: o mundo não para à espera dele.</summary>
    private void Defer(MultiverseRegistry registry, Action press)
    {
        _turn = new Turn(_host.Current, () =>
        {
            Persist(registry);
            press();
        }, Time.GetTimestamp(), OwesToday(registry) ? _sliceTookMs : 0);
        (_hourOpen, _openedAt) = (-1, _turn.Began);
    }

    /// <summary>Atende um pedido com o portão, sem parar o relógio: o save em curso é esperado antes, com o portão livre. Se o mundo correr tanto que sempre haja outro começando, o último é
    /// esperado aqui mesmo.</summary>
    private T Calm<T>(Func<T> ask)
    {
        for (int left = 50; ; left--)
        {
            Quiet();
            if (!Monitor.IsEntered(_library.Gate)) _library.WaitDaySave();
            lock (_library.Gate)
                if (left == 0 || !(_library.SavingDay || Slicing)) return ask();
        }
    }

    /// <summary>Grava o mundo aberto e depois o registro. Ele se grava ao lado do relógio (com mil pessoas o save inteiro o parava 0,45 s) e o registro vem quando ele entra no banco
    /// (<see cref="OnSaved"/>, a cada ciclo do laço, também em pausa).</summary>
    private void Keep(Place place)
    {
        _library.FinishDailySave(wait: true); // o que ainda se grava pode ser desta mesma hora, de antes da mudança
        _library.SaveDaily(place.World);
    }

    /// <summary>A mesma conta, sem gravar. Verdadeiro se o mundo e o registro mudaram; <paramref name="press"/> é o que vem depois de gravar (a fatia do dia, o universo que acaba).
    /// <paramref name="turning"/>: é a virada do dia, a única hora em que um desfecho se decide.</summary>
    private bool Collide(Place place, out Action? press, bool turning = false)
    {
        press = null;
        var (registry, id, world, _, _) = place;
        if (IncursionActs.RulesOf(world) is not { } rules && registry.Incursions is null) return false;
        if (registry.Find(id) is not { } here) return false;
        if (here.Ended is { } end)
        {
            if (ReferenceEquals(world, _host.Current)) CallAway(end.IncursionId, () => Resolve(end.IncursionId)); // uma queda no fim, ou um save aberto por fora: ninguém joga num universo que acabou
            return false;
        }
        rules = IncursionActs.RulesOf(world) ?? IncursionRules.Default;
        var book = registry.UseIncursions();
        long dayMs = DayMs(world), elapsed = world.CurrentDate.TotalMilliseconds - here.OffsetMs;
        bool open = ReferenceEquals(world, _host.Current), changed = false;

        if (world.Multiverse!.Deeds is { Count: > 0 })
            foreach (var deed in world.TouchMultiverse().TakeDeeds())
            {
                if (book.Counted(id, deed))
                {
                    changed |= Again(place, book, deed);
                    continue;
                }
                changed |= Weigh(place, book, rules, deed, elapsed);
                book.Count(id, deed);
            }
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
        if (open && turning) changed |= Decide(place, book, rules, dayMs);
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
                else if (npc is { IsAlive: true }) CrossingRoll.Fizzle(world, ctx, npc, CrossingRefusal.Nowhere); // rasgou para lugar nenhum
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

    /// <summary>Um ato que o livro já contou, num dia revivido porque o save dele falhou: o livro fica como está, e o mundo refaz a parte dele.</summary>
    private static bool Again(Place place, IncursionBook book, IncursionDeed deed)
    {
        if (deed.Kind == IncursionDeedKind.Tear && deed.Npc is { } who && book.OngoingOf(place.Id) is null && place.World.FindNpc(who) is { IsAlive: true } npc)
            CrossingRoll.Fizzle(place.World, place.Context, npc, CrossingRefusal.Nowhere); // rasgara para lugar nenhum
        return deed.Kind is IncursionDeedKind.Tear or IncursionDeedKind.Mend or IncursionDeedKind.CauseGone;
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

    /// <summary>Quem está onde os mundos se tocam e consegue andar passa a pé: sem poder, sem rolagem.</summary>
    private static bool OnBreach(MultiverseRegistry registry, WorldState world, Npc npc, Guid to) =>
        IncursionActs.Ongoing(world) is { } rift && registry.Find(to) is { Ended: null } other && other.Seed == rift.OtherSeed
        && rift.RadiusAt(world.CurrentDate.TotalMilliseconds, DayMs(world)) is > 0 and var radius && rift.Covers(npc.CurrentLocation, radius);

    /// <summary>Passa pela fenda, e não pelo meio que tem: vem antes de começar a abrir uma passagem. Quem já passou por uma traz a resposta dela.</summary>
    private static bool ByRift(MultiverseRegistry registry, WorldState world, Npc npc, Voyager voyager, Guid to) =>
        voyager.Request?.Rolled is null && (voyager.ByOrder || IncursionSystem.Walks(world, npc)) && OnBreach(registry, world, npc, to);

    /// <summary>Em cima da fenda, sem poder andar e sem outro meio de atravessar: a recusa diz por quê. Com um poder ou um objeto, valem as regras dele.</summary>
    private static bool HeldAtRift(MultiverseRegistry registry, WorldState world, Npc npc, Voyager voyager, Guid to) =>
        voyager is { ByOrder: false, Paid: false } && voyager.Request?.Rolled is null && !IncursionSystem.Walks(world, npc) && OnBreach(registry, world, npc, to)
        && CrossingMeans.Of(world, npc, jump: false, voyager.PowerId, CrossingMeans.IsHome(world, npc, registry.Find(to)?.Seed)) is null;

    public const string HeldAtRiftError = "Pela fenda só passa quem anda até ela. Quem está preso, seguro, caído ou de cama não chega lá.";

    /// <summary>O que o dia pede ao lado do mundo aberto: o universo que acaba, a fatia de quem está parado e deve, e, na véspera, o refúgio pronto. O prazo que chegou sem que o outro lado
    /// tenha vivido até ele espera mais um dia.</summary>
    private void Press(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs)
    {
        if (Slicing) return;
        var slices = new List<UniverseSlice>();
        var (endings, eves) = (new List<string>(), new List<string>());
        var slice = SliceOf(registry, book, rules, dayMs);
        foreach (var open in book.Records.Where(r => !r.Over).ToArray())
        {
            if (open.SettledElapsedMs is not null)
            {
                if (!Homeless(open, registry.ActiveId)) endings.Add(open.Id);
                continue;
            }
            var record = open.DeadlineElapsedMs <= registry.ElapsedMs ? Postpone(registry, book, open, dayMs) : open;
            foreach (var side in Parked(registry, record))
                if (GoalToday(registry, record, side, rules, dayMs, slice(side)) is { } to) slices.Add(new UniverseSlice(side, to));
            if (record.DeadlineElapsedMs - registry.ElapsedMs <= dayMs) eves.Add(record.Id);
        }
        if (slices.Count + endings.Count + eves.Count > 0) CallSlices(registry, slices, endings, eves);
        else if (!Nearing(registry, rules, dayMs)) Stand(_ending, forget: true);
        else MountLead(registry, book, rules, dayMs);
    }

    private void MountLead(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs) =>
        Mount(registry, [.. book.Records.Where(r => InLead(registry, r, rules, dayMs)).SelectMany(r => Parked(registry, r)).Distinct().Where(side => ReadyOf(side) is null).Take(MaxReady)]);

    /// <summary>Na reta final: os mundos parados dela ficam montados até o fim.</summary>
    private static bool InLead(MultiverseRegistry registry, IncursionRecord record, IncursionRules rules, long dayMs) =>
        !record.Over && record.SettledElapsedMs is null && record.DeadlineElapsedMs - registry.ElapsedMs < (rules.Debt.LeadDays + 1) * dayMs; // o fim pedido à tarde vem LeadDays dias depois da próxima virada

    /// <summary>Alguma incursão ainda precisa do que está montado.</summary>
    private static bool Nearing(MultiverseRegistry registry, IncursionRules rules, long dayMs) =>
        registry.Incursions?.Records.Any(r => r is { Over: false, SettledElapsedMs: not null } || InLead(registry, r, rules, dayMs)) == true;

    private Task _mounting = Task.CompletedTask;

    /// <summary>Monta, ao lado do relógio, os mundos parados que a reta final vai usar: é quase metade de uma fatia, e nada do que ele faz entra na história. Por isso a virada do dia não o
    /// espera; só a fatia seguinte. Se falhar, ela monta o seu.</summary>
    private void Mount(MultiverseRegistry registry, Guid[] sides)
    {
        if (sides.Length == 0 || !_mounting.IsCompleted) return;
        _mounting = Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            foreach (var side in sides)
                try
                {
                    SnapshotBlocks? blocks;
                    lock (_library.Gate) blocks = side == _library.CurrentId ? null : _library.ReadBlocks(side);
                    if (blocks is null) continue;
                    var restored = RestoredWorld.Of(blocks);
                    lock (_library.Gate)
                    {
                        if (side == _library.CurrentId || registry.Find(side) is not { Ended: null }) continue;
                        _library.AdoptDormant(side, restored);
                        Ready(new Near(side, restored.World, new BufferingWorldEventSink()));
                    }
                }
                catch (Exception e)
                {
                    _log?.LogError(e, "O universo {Universe} não pôde ser montado antes da hora", side);
                }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>O tamanho da fatia de cada universo parado. O trabalho do dia é um só: os que devem demais o dividem por igual.</summary>
    private Func<Guid, long> SliceOf(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs)
    {
        int ceiling = _host.Current.Multiverse!.Rules.CatchUpMaxDays, sharing = Behindhand(registry, book, rules, dayMs);
        return universe => rules.Debt.SliceDays(_library.Info(universe)?.Population ?? 0, ceiling, sharing);
    }

    /// <summary>Quantos universos parados têm o que viver hoje.</summary>
    private static int Behindhand(MultiverseRegistry registry, IncursionBook book, IncursionRules rules, long dayMs) =>
        book.Records.Where(r => !r.Over).Sum(r => new[] { r.A.Universe, r.B.Universe }
            .Count(side => side != registry.ActiveId && registry.Find(side) is { Ended: null } && r.SettledElapsedMs is null && GoalToday(registry, r, side, rules, dayMs, 1) is not null));

    private bool OwesToday(MultiverseRegistry registry) => registry.Incursions is { } book && (book.Records.Any(r => r is { Over: false, SettledElapsedMs: not null }) || Behindhand(registry, book, RulesHere(), DayMs(_host.Current)) > 0);

    /// <summary>Até que data a fatia de hoje leva um universo parado: a que já se pediu, ou a que se pede assim que o save desta virada entrar no banco.</summary>
    private long ReachedToday(MultiverseRegistry registry, IncursionRecord record, Guid side, IncursionRules rules, long dayMs) =>
        _turn is null ? _sliceTo.GetValueOrDefault(side)
            : GoalToday(registry, record, side, rules, dayMs, SliceOf(registry, registry.Incursions!, rules, dayMs)(side)) ?? 0;

    private static IncursionRecord Postpone(MultiverseRegistry registry, IncursionBook book, IncursionRecord record, long dayMs)
    {
        book.Put(record = record with { DeadlineElapsedMs = registry.ElapsedMs + dayMs });
        return record;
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
        {
            _library.WaitDaySave();
            lock (_library.Gate) Settle();
        }
        _slicing.Wait();
        _mounting.Wait();
    }

    /// <summary>O mundo aberto anda mais devagar enquanto a fatia vive ao lado, e nunca trava: cada hora dele dura ao menos <see cref="HourMs"/>. Se ao meio-dia ela ainda corre, as horas que
    /// faltam esperam cada uma a sua parte, até <see cref="HourLateMs"/>. Se nem assim ela cabe no dia (uma máquina lenta), a espera se reparte desde já por todas as horas, até
    /// <see cref="HourSlowMs"/>: vem em pedaços, e não inteira na última hora, que só espera o que ainda sobrar. Só regula o passo: o que o parado viveu chega ao registro na virada do dia,
    /// seja qual for a máquina.</summary>
    private bool Behind(WorldState world)
    {
        if (!Slicing) return false;
        long hours = world.Calendar.HoursPerDay, total = world.CurrentDate.TotalHours, hour = total % hours;
        if (hour == hours - 1) return true;
        if (_hourOpen == total) return false;
        if (Time.GetElapsedTime(_openedAt).TotalMilliseconds < HourFor(LeftMs(hours) / (hours - 1 - hour), early: hour * 2 < hours)) return true;
        (_hourOpen, _openedAt) = (total, Time.GetTimestamp());
        return false;
    }

    /// <summary>Quanto dura esta hora, com <paramref name="share"/> ms do que falta para cada hora que resta.</summary>
    private static double HourFor(double share, bool early) =>
        share > HourLateMs ? Math.Min(share, HourSlowMs) : early ? HourMs : Math.Clamp(share * Slack, HourMs, HourLateMs);

    /// <summary>Quanto ainda falta, em tempo real, do que a virada de hoje pôs ao lado do mundo: o save dela e a fatia que só começa depois dele, ou o resto da fatia.</summary>
    private double LeftMs(long hours)
    {
        if (_turn is { } turn) return Math.Max(0, _saveTookMs - Time.GetElapsedTime(turn.Began).TotalMilliseconds) + turn.SliceMs;
        double spent = Time.GetElapsedTime(_sliceBegan).TotalMilliseconds, lived = Interlocked.Read(ref _sliceLived) / (double)Math.Max(1, _sliceDays * hours);
        if (lived < 0.1) return Math.Max(0, Math.Max(_sliceTookMs, spent * 2) - spent); // cedo demais para medir o passo dela: vale o que a anterior levou
        return Time.GetElapsedTime(Interlocked.Read(ref _livingBegan)).TotalMilliseconds * Math.Max(0, 1 - lived) / lived; // montar o mundo não conta como passo
    }

    private const double Slack = 1.5; // folga: a fatia que demora mais do que a anterior acaba antes da última hora; a que acaba cedo solta as horas que faltam
    private const double HourMs = 40, HourLateMs = 120, HourSlowMs = 200; // quanto uma hora do mundo aberto dura, no mínimo, com uma fatia ao lado, com uma atrasada e com uma que não cabe no dia: abaixo do que se sente como travada
    private double _saveTookMs = 250; // quanto a última virada esperou o save do dia
    private double _sliceTookMs = 2500; // quanto levou a última fatia; a primeira, sem medida, conta como longa
    private long _sliceBegan, _livingBegan, _openedAt, _hourOpen;

    /// <summary>O relógio que mede o passo das horas; um teste põe o dele.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>A cada hora vivida ao lado, para os testes: uma máquina lenta.</summary>
    public Action? HourAside { get; set; }

    /// <summary>O processo caiu no meio de uma fatia: ela é vivida até onde ia, antes da próxima virada, como se nada tivesse acontecido.</summary>
    private void Resume()
    {
        lock (_library.Gate)
        {
            if (Slicing || Registry() is not { } registry) return;
            var left = (registry.Slices ?? []).Where(s => s.Universe != registry.ActiveId && registry.Find(s.Universe) is { Ended: null }).ToArray();
            long dayMs = DayMs(_host.Current);
            var open = (registry.Incursions?.Records ?? []).Where(r => !r.Over).ToArray();
            string[] endings = [.. open.Where(r => r.SettledElapsedMs is not null && !Homeless(r, registry.ActiveId)).Select(r => r.Id)],
                eves = [.. open.Where(r => r.SettledElapsedMs is not null ? Homeless(r, registry.ActiveId) : r.DeadlineElapsedMs - registry.ElapsedMs <= dayMs).Select(r => r.Id)];
            if (left.Length + endings.Length + eves.Length > 0)
            {
                CallSlices(registry, left, endings, eves);
                return;
            }
            if (registry.Slices is null) return;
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
    /// cancela para a de hoje: a de amanhã retoma de onde parou, e a colisão espera o que faltar. Antes dela, os universos que acabam (<paramref name="endings"/>); depois, o refúgio de quem
    /// pode precisar dele amanhã (<paramref name="eves"/>).</summary>
    private void CallSlices(MultiverseRegistry registry, IReadOnlyList<UniverseSlice> slices, IReadOnlyList<string> endings, IReadOnlyList<string> eves)
    {
        long dayMs = DayMs(_host.Current);
        (_sliceLived, _sliceDays) = (0, slices.Sum(s => Math.Max(0, s.ToMs - registry.Find(s.Universe)!.SimulatedToMs) / dayMs) + (endings.Count + eves.Count(NeedsShelter)) * EndDays);
        registry.Slicing(slices.Count > 0 ? slices : null);
        Persist(registry);
        _sliceStop = false;
        _slice = null;
        _sliceTo.Clear();
        foreach (var (universe, to) in slices) _sliceTo[universe] = to;
        _sliceBegan = Time.GetTimestamp(); // a hora que já espera (desde a virada) não recomeça a contar
        _slicing = Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            int lived = 0;
            _mounting.Wait(); // o que a virada de ontem começou a montar é desta fatia
            try
            {
                foreach (string incursion in endings) Perish(registry, incursion);
                foreach (var (universe, to) in slices)
                {
                    if (PayDebt(registry, universe, to) is null) break;
                    lived++;
                }
                if (lived == slices.Count)
                    foreach (string incursion in eves) PrepareRefuge(registry, incursion);
                lock (_library.Gate)
                    if (eves.Count == 0 && !Nearing(registry, RulesHere(), dayMs)) Stand(_ending, forget: true); // amanhã ninguém precisa dele: a memória é do mundo aberto
                lock (_library.Gate) // vivida ou cancelada: nada fica por refazer. Se falhou, ela continua gravada
                {
                    registry.Slicing(null);
                    Persist(registry);
                }
            }
            catch (Exception e) // nada se perdeu: a virada de amanhã tenta de novo, de onde parou
            {
                _log?.LogError(e, "O que corria ao lado do universo aberto falhou ({Slices} fatias, {Endings} fins)", slices.Count, endings.Count);
                lock (_library.Gate)
                {
                    Stand(null, forget: true); // o que ficou pela metade só na memória se refaz do disco
                    _slice = new MultiverseJobView(Guid.NewGuid(), lived < slices.Count ? slices[lived].Universe : _library.CurrentId, "failed", 0, 0, 0, 0, true, false, false, true, e.Message);
                }
            }
            finally
            {
                lock (_library.Gate)
                {
                    foreach (var (universe, _) in slices.Skip(lived)) _sliceTo.Remove(universe);
                    _sliceTookMs = Math.Max(Time.GetElapsedTime(_sliceBegan).TotalMilliseconds, _sliceTookMs * 0.8); // desce devagar: uma fatia curta não encurta a próxima
                }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Hoje se abre o refúgio de quem joga: é o que mais pesa numa véspera, e o passo das horas conta com isso.</summary>
    private bool NeedsShelter(string incursionId) => Registry() is { Incursions: { } book } registry && book.Find(incursionId) is { Over: false } record
        && Fate(registry, RulesHere(), record) is var fate && Both(fate) && Homeless(fate, registry.ActiveId) && ShelterOf(registry, incursionId) is null;

    /// <summary>O universo aberto acabou: ele espera nesta virada só o tempo de quem joga passar para o refúgio.</summary>
    private void CallAway(string incursionId, Action leave)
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
                    leave();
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

    /// <summary>O universo aberto já tinha acabado: quem joga vai para onde a gente dele foi.</summary>
    private void Resolve(string incursionId)
    {
        Quiet();
        lock (_doors)
            lock (_library.Gate)
                if (Registry() is { } open && open.Find(open.ActiveId) is { Ended: { } end }) Evacuate(open, end, open.Incursions?.Find(incursionId));
    }

    /// <summary>Ao abrir um mundo (o processo subiu, ou o menu o carregou): o universo que já acabou leva quem joga para onde a gente dele foi, e o que uma queda deixou pela
    /// metade se cumpre.</summary>
    private void LeaveEnded()
    {
        string? incursion = null, boarding = null;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return;
            if (registry.Find(registry.ActiveId)?.Ended is { } end) incursion = end.IncursionId;
            else if (Boarding(registry) is { } last) boarding = last.Id; // decidido, e a queda veio antes de quem joga passar
            else if (registry.Incursions?.Records.LastOrDefault(r => r.Riders is not null && (r.Over || (r.SettledElapsedMs is not null && !Homeless(r, registry.ActiveId)))) is { } record) Seat(registry, record);
        }
        if (incursion is not null) Resolve(incursion);
        if (boarding is null) return;
        lock (_doors) Board(boarding, []);
    }

    /// <summary>O universo parado vive até <paramref name="toMs"/> (data dele, em horas cheias), fora do portão e com o andamento à vista. Nulo se pararam antes: o que foi vivido
    /// está gravado. Vivido até o fim, ele fica montado (<see cref="_ready"/>), e é dele que se segue da próxima vez, sem reler o disco. Sem <paramref name="stopping"/>, ninguém o para no meio.</summary>
    private Near? PayDebt(MultiverseRegistry registry, Guid id, long toMs, bool stopping = true)
    {
        Near? near;
        SnapshotBlocks? blocks = null;
        lock (_library.Gate)
        {
            if ((near = ReadyOf(id)) is null) blocks = _library.ReadBlocks(id) ?? throw new InvalidDataException("este universo não tem instante gravado");
            _library.KeepOpen(id);
            Forget(id); // enquanto vive, ninguém abre este mundo pela metade
        }
        try
        {
            var restored = blocks is null ? null : RestoredWorld.Of(blocks);
            near ??= new Near(id, restored!.World, new BufferingWorldEventSink());
            var (_, world, sink) = near;
            MultiverseJobView job;
            lock (_library.Gate)
            {
                if (restored is not null) _library.AdoptDormant(id, restored);
                if (Recover(registry, world, ContextOf(world, sink))) _library.SaveDormant(id, world, sink);
                long from = world.CurrentDate.TotalMilliseconds, to = toMs / WorldMillis.PerHour * WorldMillis.PerHour;
                if (to <= from) // já vivido, e uma queda impediu o registro de saber
                {
                    registry.Simulated(id, from);
                    Persist(registry);
                    Ready(near);
                    return near;
                }
                job = new MultiverseJobView(Guid.NewGuid(), id, "catchingUp", from, from, to, 0, false, false, false, false, "");
                _slice = job;
            }
            bool whole = false;
            try
            {
                return (whole = Live(job, world, sink, aside: true, stopping)) ? near : null;
            }
            finally
            {
                lock (_library.Gate)
                {
                    var last = _slice! with { Stage = whole ? "done" : "cancelled", Done = true, Partial = !whole, AtMs = world.CurrentDate.TotalMilliseconds };
                    if (whole) last = last with { Progress = 1 };
                    _slice = last;
                    if (whole) Ready(near);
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
        if (ShelterOf(registry, incursionId) is { } already) return Open(registry, already.Id);
        long before = startElapsedMs + registry.Find(from.Id)!.OffsetMs - 1;
        var opened = OpenBranch(registry, from.Id, from.World, from.Save, Math.Max(0, before), null, source, numbered: false, ready: true);
        if (!opened.Ok) throw new InvalidDataException(opened.Error);
        var (id, world, _) = opened.Value!;
        BufferingWorldEventSink sink;
        lock (_library.Gate) sink = ReadyOf(id)?.Sink ?? new BufferingWorldEventSink();
        return new Place(registry, id, world, ContextOf(world, sink), () => SaveDormant(id, world, sink));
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
    /// por ele, como no de quem sai do jogo (#63); a vida tomada segue livre. Só então a lista se apaga: uma queda antes disso a cumpre de novo.
    /// Sem <paramref name="keep"/>, isso fica para a virada do dia (<see cref="Cross"/>), que grava o mundo ao lado do relógio.</summary>
    private void Seat(MultiverseRegistry registry, IncursionRecord record, bool keep = true)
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
        if (!keep) return;
        _library.Save(world);
        foreach (var rider in record.Riders!.Where(r => r.CrossingId is not null)) registry.Arrived(rider.CrossingId!);
        registry.Incursions!.Seated(record.Id);
        Persist(registry);
    }

    // --- o que se pede de fora ---

    /// <summary>Começa uma incursão. O admin manda (com a causa que quiser, a de ordem por padrão); o jogador rasga com o poder ou o artefato do corpo que conduz.</summary>
    public Outcome<IncursionView> StartIncursion(StartIncursionRequest request, Voyager? voyager = null) => Calm(() => Start(request, voyager));

    private Outcome<IncursionView> Start(StartIncursionRequest request, Voyager? voyager)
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
            Collide(place, keep: true);
        }
        return book.OngoingOf(place.Id) is { } started ? View(registry, started) : Outcome<IncursionView>.Refuse(409, NoPartner);
    }

    private const string NoPartner = "Não há outro universo livre com que este possa colidir.";

    /// <summary>Tira força de uma incursão. O admin tira o que quiser (tudo, por padrão); o jogador usa o poder ou o remédio do corpo que conduz.</summary>
    public Outcome<IncursionView> MendIncursion(string id, double? amount, Voyager? voyager = null) => Calm(() => Mend(id, amount, voyager));

    private Outcome<IncursionView> Mend(string id, double? amount, Voyager? voyager)
    {
        if (Ready(out var registry, out var refused) is not { } place) return refused;
        var book = registry!.UseIncursions();
        if (book.Find(id) is not { } record) return Outcome<IncursionView>.Refuse(404, "incursão desconhecida");
        if (record.Over || record.SettledElapsedMs is not null) return Outcome<IncursionView>.Refuse(409, "Esta incursão já acabou.");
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
        Collide(place, keep: true);
        return View(registry, book.Find(id)!);
    }

    /// <summary>Traz o prazo para a primeira virada com a reta final inteira antes dela (<see cref="IncursionDebt.LeadDays"/>), com o desfecho pedido (só admin, para teste): daí em diante é a mesma colisão do prazo. O que ela pede
    /// ao lado do mundo começa numa virada, como sempre: pedido às dez da noite para aquela meia-noite, o mundo pararia à espera.</summary>
    public Outcome<IncursionView> EndIncursion(string id, string outcomeId) => Calm(() => End(id, outcomeId));

    private Outcome<IncursionView> End(string id, string outcomeId)
    {
        if (Ready(out var registry, out var refused) is not { } place) return refused;
        var (rules, book) = (RulesHere(), registry!.UseIncursions());
        if (book.Find(id) is not { } record) return Outcome<IncursionView>.Refuse(404, "incursão desconhecida");
        if (record.Over || record.SettledElapsedMs is not null) return Outcome<IncursionView>.Refuse(409, "Esta incursão já acabou.");
        if (rules.Outcomes.FirstOrDefault(o => o.Id == outcomeId) is not { } outcome) return Outcome<IncursionView>.Refuse(404, "outcomeId: desfecho que este mundo não declara");
        _library.FinishDailySave(wait: true); // o registro não passa à frente do mundo
        book.Put(record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, DeadlineElapsedMs = IncursionBook.TurnFrom(registry.ElapsedMs + rules.Debt.LeadDays * DayMs(place.World), registry.Find(place.Id)!.OffsetMs, DayMs(place.World)) });
        Persist(registry);
        if (!Slicing) MountLead(registry, book, rules, DayMs(place.World)); // não espera a virada: montar não entra na história
        if (!TurnsDay(place.World)) return View(registry, book.Find(id)!);
        Press(registry, book, rules, DayMs(place.World));
        return View(registry, book.Find(id)!);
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
        if (record is { Over: false, SettledElapsedMs: { } settled }) record = record with { EndedElapsedMs = settled }; // já se sabe como acabou; o que falta corre ao lado
        var rules = RulesHere();
        long dayMs = DayMs(_host.Current), at = record.EndedElapsedMs ?? registry.ElapsedMs, viewer = registry.Find(registry.ActiveId)?.OffsetMs ?? 0;
        bool waiting = !record.Over && (record.OutcomeId is not null || record.DeadlineElapsedMs > record.StartElapsedMs + IncursionTimes.LengthMs(record.Stages, dayMs));
        long turn = IncursionBook.TurnFrom(record.DeadlineElapsedMs, viewer, dayMs); // a hora em que ela vem mesmo, não a que o relógio só atravessa
        record = record with { DeadlineElapsedMs = turn };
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
            Owing: IncursionBook.Owing(registry, record, rules, dayMs, SliceOf(registry, registry.Incursions!, rules, dayMs), id => ReachedToday(registry, record, id, rules, dayMs)));
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
