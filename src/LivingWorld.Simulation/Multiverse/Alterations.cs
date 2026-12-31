using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>De que é o rastro: uma vida tirada ou salva, um nascimento, outro fato, a chegada, um objeto deixado.</summary>
public enum AlterationKind { Life, Birth, Deed, Crossing, LeftObject }

/// <summary>Um acontecimento que alguém de fora mudou aqui. <paramref name="Touched"/>: com quem foi, se foi com alguém.</summary>
public sealed record AlterationTrace(
    long Id, long AtMs, AlterationKind Kind, double Weight, NpcId Who, CellCoord Place,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CityId? City = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Touched = null);

/// <summary>Um objeto de poder que <paramref name="Npc"/> trouxe de fora.</summary>
public sealed record BroughtObject(NpcId Npc, long ItemId);

/// <summary>O sinal deste universo: <paramref name="Signal"/> medido em <paramref name="AtMs"/>, os rastros que ainda contam e <paramref name="NoticedAt"/>, o tamanho a partir do qual ele tem de crescer
/// para dar na vista outra vez; <paramref name="Peak"/>, o que ele tinha quando deu na vista. <paramref name="DueMs"/>: quando a próxima percepção chega (0 = nenhuma), e <paramref name="Exact"/>, se já é a que diz lugar e pessoa.</summary>
public sealed record AlterationLedger(
    double Signal, long AtMs, long LastId, IReadOnlyList<AlterationTrace> Traces,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double NoticedAt = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long DueMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Exact = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BroughtObject>? Brought = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Peak = 0);

/// <summary>O que se percebe de uma alteração: primeiro o ano, a cidade e o tamanho (1 a 3); depois o lugar e a pessoa.</summary>
public sealed record AlterationReading(int Year, CityId? City, int Size, CellCoord? Place = null, NpcId? Who = null);

/// <summary>#1173: alterar a história deixa rastro. A conta é por acontecimento em que entra alguém de fora, nunca varrendo o mundo; sem viajante, nada roda. O que se faz por outra pessoa não traz
/// ninguém de fora no acontecimento, e por isso não deixa rastro.</summary>
public static class Alterations
{
    internal const string NoticeEvent = "altered";
    private const int TracesKept = 24;

    internal static AlterationRules? RulesOf(WorldState world) => world.Multiverse?.Rules.Alteration;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    /// <summary>O sinal de agora, já apagado pelo tempo que passou; zero onde ninguém de fora mexeu.</summary>
    public static double SignalOf(WorldState world) =>
        RulesOf(world) is { } rules && world.Multiverse!.Alteration is { } ledger ? Faded(ledger.Signal, world, rules, ledger.AtMs) : 0;

    private static double Faded(double signal, WorldState world, AlterationRules rules, long sinceMs) =>
        Math.Max(0, signal - rules.FadePerDay * Math.Max(0, world.CurrentDate.TotalMilliseconds - sinceMs) / DayMs(world));

    // --- o que aconteceu ---

    /// <summary>Um acontecimento do mundo, depois de registrado. Sai na primeira linha onde nunca chegou ninguém de fora.</summary>
    internal static void OnEvent(WorldState world, TickContext ctx, WorldEventKind kind, string payload, string source)
    {
        if (world.Multiverse is not { Travelers.Count: > 0, Rules.Alteration: { } rules } state || SignificanceCalculator.IsOfNature(source)) return;
        if (Silent(kind) || Suffered(kind) || state.Travelers.All(t => world.FindNpc(t.Body) is not { IsAway: false })) return;
        string[] parts = payload.Split('|');
        if (kind == WorldEventKind.TravelerArrived)
        {
            if (Id(parts, 0) is { } came && Outsider(world, state, came)) Add(world, ctx, rules, AlterationKind.Crossing, rules.Crossing, came, null);
            return;
        }
        if (LifeIn(kind, parts) is { } life)
        {
            if (Outsider(world, state, life.Doer)) Add(world, ctx, rules, AlterationKind.Life, rules.Life, life.Doer, life.Touched);
            return;
        }
        var evt = new WorldEvent(ctx.CurrentTick, kind, payload, 0, null, source);
        var people = EventPeople.Of(evt, world);
        NpcId? outsider = null, other = null;
        var author = AuthorOf(kind, parts);
        foreach (var id in people)
            if (outsider is null && (Mutual(kind) || id == author) && Outsider(world, state, id)) outsider = id;
            else other ??= id;
        if (outsider is not { } who) return;
        if (kind == WorldEventKind.Birth)
        {
            Add(world, ctx, rules, AlterationKind.Birth, rules.Birth, who, null);
            return;
        }
        double significance = SignificanceCalculator.Compute(evt, world, world.HistoryRules);
        if (significance >= rules.DeedFrom) Add(world, ctx, rules, AlterationKind.Deed, rules.Deed * significance, who, other);
    }

    /// <summary>Veio de outro universo por conta própria: o agente do guardião (#1174) não deixa rastro.</summary>
    private static bool Outsider(WorldState world, MultiverseState state, NpcId npc) =>
        state.LinkOf(npc) is { } link && link.HomeSeed != Guardians.HomeSeed && !(link.HomeSeed == world.Seed && link.SplitAt is null); // quem voltou para casa num corpo novo é daqui

    /// <summary>O que não muda a história de ninguém daqui: a partida e as etapas da passagem (o rastro é o da chegada), a morte do próprio viajante, e a morte que já contou no golpe que a causou.</summary>
    private static bool Silent(WorldEventKind kind) => kind is WorldEventKind.TravelerDeparted or WorldEventKind.GuardianActed or WorldEventKind.PassageStage or WorldEventKind.PassageBroken or WorldEventKind.PassageWitnessed
        or WorldEventKind.CrossingWentWrong or WorldEventKind.Death or WorldEventKind.Homicide or WorldEventKind.Starvation or WorldEventKind.Dehydration or WorldEventKind.Exhaustion
        or WorldEventKind.Disease or WorldEventKind.Accident or WorldEventKind.OldAge or WorldEventKind.MaternalDeath or WorldEventKind.Executed or WorldEventKind.PresumedDead or WorldEventKind.DeathNewsHeard;

    /// <summary>Quem fez: o primeiro que o fato cita; no idoso acolhido, quem o acolheu. Ser atacado ou visto não é mexer na história.</summary>
    private static NpcId? AuthorOf(WorldEventKind kind, string[] parts) =>
        EventPeople.FieldsOf(kind) is { Length: > 0 } fields ? Id(parts, kind == WorldEventKind.ElderTakenIn ? fields[1] : fields[0]) : null;

    /// <summary>O que dois fazem juntos: vale para quem for de fora, em qualquer dos lados.</summary>
    private static bool Mutual(WorldEventKind kind) => kind is WorldEventKind.Birth or WorldEventKind.Marriage or WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipSucceeded;

    /// <summary>O que acontece a alguém sem que ele faça nada: quem sofreu não mexeu na história. Agressão, furto e sequestro já citam só quem fez (<see cref="EventPeople"/>).</summary>
    private static bool Suffered(WorldEventKind kind) => kind is WorldEventKind.KidnappingEnded or WorldEventKind.TheftDiscovered or WorldEventKind.Verdict or WorldEventKind.Arrested or WorldEventKind.Banished or WorldEventKind.Pardoned
        or WorldEventKind.StillBirth or WorldEventKind.ChildStranded or WorldEventKind.EngagementStrained
        or WorldEventKind.PlayerDisappeared or WorldEventKind.Returned or WorldEventKind.IncursionStage or WorldEventKind.IncursionEnded or WorldEventKind.RefugeesArrived or WorldEventKind.GaleInjury
        or WorldEventKind.OutbreakStarted or WorldEventKind.DiseaseIntroduced or WorldEventKind.PowerWeakened or WorldEventKind.PossessionExpelled or WorldEventKind.PossessionConcluded or WorldEventKind.AspirationEnded;

    /// <summary>Uma vida tirada (a agressão que matou) ou salva (a criança perdida que alguém achou, o órfão acolhido, o desaparecido encontrado): quem fez e com quem.</summary>
    private static (NpcId Doer, NpcId Touched)? LifeIn(WorldEventKind kind, string[] parts)
    {
        var (doer, touched, taken) = kind switch
        {
            WorldEventKind.Assault => (0, 1, 4),
            WorldEventKind.DomesticViolence => (0, 1, 5),
            WorldEventKind.ChildFound or WorldEventKind.OrphanTakenIn or WorldEventKind.DisappearedFound => (1, 0, -1),
            _ => (-1, -1, -1),
        };
        if (doer < 0 || taken >= 0 && (parts.Length <= taken || parts[taken] != "morto")) return null;
        return Id(parts, doer) is { } who && Id(parts, touched) is { } whom ? (who, whom) : null;
    }

    private static NpcId? Id(string[] parts, int at) =>
        at < parts.Length && long.TryParse(parts[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id >= 0 ? new NpcId(id) : null; // 0 é a primeira pessoa do mundo

    private static void Add(WorldState world, TickContext ctx, AlterationRules rules, AlterationKind kind, double weight, NpcId who, NpcId? touched)
    {
        if (weight <= 0 || world.FindNpc(who) is not { IsAway: false } doer) return;
        int notable = touched is { } known ? world.HistoryIndex.ByEntity(known).Count : 0, seen = 0;
        foreach (var other in PowerWitness.Watching(world, doer))
            if (other.Id != touched && other.IsAlive) seen++;
        weight *= (1 + rules.Notable * Math.Sqrt(notable)) * (rules.Unseen + rules.Witness * Math.Sqrt(seen));
        var place = PlayerGround.PoseOf(world, doer);
        var had = world.Multiverse!.Alteration;
        var trace = new AlterationTrace((had?.LastId ?? 0) + 1, world.CurrentDate.TotalMilliseconds, kind, Math.Round(weight, 6), who, place, doer.City, touched);
        Raise(world, ctx, rules, had, trace.Weight, trace);
    }

    private static void Raise(WorldState world, TickContext ctx, AlterationRules rules, AlterationLedger? had, double weight, AlterationTrace? trace)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        double before = had is null ? 0 : Faded(had.Signal, world, rules, had.AtMs), signal = Math.Round(before + weight, 9);
        if (signal <= 0 && trace is null) return;
        var traces = new List<AlterationTrace>(had?.Traces ?? []);
        if (trace is not null) traces.Add(trace);
        if (before <= 0 && trace is not null) traces.RemoveAll(t => t.Id != trace.Id); // o que veio antes já se apagou
        while (traces.Count > TracesKept) traces.Remove(traces.MinBy(t => (t.Weight, t.Id))!);
        var ledger = (had ?? new AlterationLedger(0, now, 0, [])) with
        {
            Signal = signal,
            AtMs = now,
            LastId = trace?.Id ?? had?.LastId ?? 0,
            Traces = traces,
            NoticedAt = Math.Min(had?.NoticedAt ?? 0, before),
            Peak = before <= 0 ? 0 : had!.Peak,
        };
        if (ledger.DueMs == 0 && signal * Keenest(world, rules) >= ledger.NoticedAt * Keenest(world, rules) + rules.Threshold) ledger = Expect(world, ctx, ledger, rules.DelayDays, exact: false);
        world.TouchMultiverse().Altered(ledger);
    }

    private static double Keenest(WorldState world, AlterationRules rules)
    {
        double most = Math.Max(1, Guardians.Of(world)?.Sense ?? 0);
        foreach (var one in rules.Perceivers) most = Math.Max(most, one.Strength);
        return most;
    }

    private static AlterationLedger Expect(WorldState world, TickContext ctx, AlterationLedger ledger, int days, bool exact)
    {
        long due = world.CurrentDate.TotalMilliseconds + Math.Max(1, days * DayMs(world));
        ctx.ScheduleEventAtMs(due, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{NoticeEvent}|{due}"));
        return ledger with { DueMs = due, Exact = exact };
    }

    /// <summary>#1172: mais um dia de alguém que não é daqui. <paramref name="strange"/>: o quanto difere, já sem o que esconde.</summary>
    internal static void Lived(WorldState world, TickContext ctx, double strange)
    {
        if (RulesOf(world) is { Presence: > 0 } rules && strange > 0) Raise(world, ctx, rules, world.Multiverse!.Alteration, rules.Presence * strange, null);
    }

    // --- o que ele trouxe e deixou ---

    internal static void Arrived(WorldState world, NpcId body)
    {
        if (RulesOf(world) is null) return;
        var brought = (world.PowerOrigins?.Artifacts ?? []).Where(a => a.BearerId == body.Value).Select(a => new BroughtObject(body, a.ItemId)).ToList();
        if (brought.Count == 0) return;
        var had = world.Multiverse!.Alteration ?? new AlterationLedger(0, world.CurrentDate.TotalMilliseconds, 0, []);
        world.TouchMultiverse().Altered(had with { Brought = [.. (had.Brought ?? []).Where(b => b.Npc != body), .. brought] });
    }

    /// <summary>Vai partir: o objeto de poder que trouxe e que outra pessoa tem agora, ou que ficou no chão, fica como rastro.</summary>
    internal static void Leaving(WorldState world, TickContext ctx, NpcId body)
    {
        if (RulesOf(world) is not { } rules || world.Multiverse!.Alteration is not { Brought: { } brought } had) return;
        var rest = brought.Where(b => b.Npc != body).ToList();
        world.TouchMultiverse().Altered(had with { Brought = rest.Count == 0 ? null : rest });
        foreach (var mine in brought.Where(b => b.Npc == body))
            if (world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ItemId == mine.ItemId) is { } left && left.BearerId != body.Value)
                Add(world, ctx, rules, AlterationKind.LeftObject, rules.LeftObject, body, left.BearerId > 0 ? new NpcId(left.BearerId) : null);
    }

    // --- quem percebe ---

    /// <summary>O que dá para saber agora. Nulo = o sinal está abaixo do que <paramref name="strength"/> nota, ou ainda não chegou.</summary>
    public static AlterationReading? ReadingOf(WorldState world, double strength = 1)
    {
        if (RulesOf(world) is not { } rules || world.Multiverse!.Alteration is not { Peak: > 0, Traces.Count: > 0 } ledger) return null;
        double signal = ledger.Peak * strength;
        if (signal < rules.Threshold || SignalOf(world) * strength < rules.Threshold / 2) return null; // o que já se notou se perde quando cai à metade
        var main = ledger.Traces.MaxBy(t => (t.Weight, -t.Id))!;
        int year = (int)(main.AtMs / WorldMillis.PerHour / world.Calendar.HoursPerYear), size = signal < 2 * rules.Threshold ? 1 : signal < 4 * rules.Threshold ? 2 : 3;
        return ledger.Exact && ledger.DueMs == 0 ? new AlterationReading(year, main.City, size, main.Place, main.Who) : new AlterationReading(year, main.City, size);
    }

    /// <summary>A força com que <paramref name="npc"/> sente o que mudou, de onde está; zero = não sente.</summary>
    public static double SenseOf(WorldState world, NpcId npc)
    {
        if (RulesOf(world) is not { Perceivers.Count: > 0 } rules || !world.Extraordinary.Enabled || world.CarrierOf(npc) is not { IsManifested: true } carrier) return 0;
        double most = 0;
        foreach (var one in rules.Perceivers)
            if (one.Strength > most && PowerEffects.Has(world, carrier, one.Power) && Near(world, npc, one.RangeM)) most = one.Strength;
        return most;
    }

    private static bool Near(WorldState world, NpcId npc, double rangeM)
    {
        if (rangeM <= 0) return true;
        if (world.Multiverse!.Alteration is not { Traces.Count: > 0 } ledger || world.FindNpc(npc) is not { } person) return false;
        var (from, to) = (PlayerGround.PoseOf(world, person), ledger.Traces.MaxBy(t => (t.Weight, -t.Id))!.Place);
        double dx = from.X - to.X, dy = from.Y - to.Y;
        return Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM <= rangeM;
    }

    internal static void Notice(WorldState world, TickContext ctx, long due)
    {
        if (RulesOf(world) is not { } rules || world.Multiverse!.Alteration is not { } ledger || ledger.DueMs != due) return;
        bool exact = ledger.Exact;
        ledger = ledger with { DueMs = 0, NoticedAt = SignalOf(world), Peak = Math.Max(SignalOf(world), ledger.Peak) };
        world.TouchMultiverse().Altered(ledger);
        if (world.Extraordinary.Enabled && rules.Perceivers.Count > 0)
            foreach (var (carrier, npc) in world.LivingCarriers().OrderBy(c => c.Npc.Id.Value).ToList())
                if (!npc.IsAway && SenseOf(world, carrier.CarrierId) is > 0 and var strength && ReadingOf(world, strength) is { } reading)
                    world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, Tell(world, npc, reading), 75, world.CurrentDate.TotalHours, reading.Who is { } who && who != npc.Id ? [who] : [],
                        PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold);
        if (!exact) world.TouchMultiverse().Altered(Expect(world, ctx, ledger, rules.PreciseDays, exact: true));
        Guardians.Noticed(world, ctx);
    }

    // --- quem conserta (#1174) ---

    /// <summary>O sinal perde <paramref name="amount"/>; com <paramref name="all"/>, some, e com ele os rastros.</summary>
    internal static void Ease(WorldState world, double amount, bool all = false)
    {
        if (world.Multiverse?.Alteration is not { } ledger) return;
        double signal = all ? 0 : Math.Round(Math.Max(0, SignalOf(world) - amount), 9);
        world.TouchMultiverse().Altered(ledger with
        {
            Signal = signal,
            AtMs = world.CurrentDate.TotalMilliseconds,
            NoticedAt = Math.Min(ledger.NoticedAt, signal),
            Peak = all ? 0 : ledger.Peak,
            Traces = all ? [] : ledger.Traces,
            DueMs = all ? 0 : ledger.DueMs,
            Exact = !all && ledger.Exact,
        });
    }

    /// <summary>Tira do mundo o que <paramref name="npc"/> trouxe: o que ainda está com ele ou, com <paramref name="anywhere"/>, onde estiver. Quantos eram.</summary>
    internal static int TakeBack(WorldState world, TickContext ctx, NpcId npc, bool anywhere)
    {
        if (world.Multiverse?.Alteration is not { Brought: { } brought } had) return 0;
        var taken = new List<BroughtObject>();
        foreach (var mine in brought.Where(b => b.Npc == npc).ToList())
            if (world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ItemId == mine.ItemId) is { } state && (anywhere || state.BearerId == npc.Value))
            {
                PowerArtifacts.Spend(world, ctx, state);
                taken.Add(mine);
            }
        if (taken.Count == 0) return 0;
        var rest = brought.Except(taken).ToList();
        world.TouchMultiverse().Altered(had with { Brought = rest.Count == 0 ? null : rest });
        return taken.Count;
    }

    private static string Tell(WorldState world, Npc npc, AlterationReading reading)
    {
        string where = reading.City is { } city && world.FindCity(city) is { } town ? $" em {town.Name}" : "", size = reading.Size switch { 1 => "pequena", 2 => "grande", _ => "enorme" };
        string what = string.Create(CultureInfo.InvariantCulture, $"{npc.Name} sentiu que a história mudou: uma coisa {size}{where}, no ano {reading.Year}, que não era para ser assim");
        return reading.Who is { } who ? who == npc.Id ? what + ", e foi por sua causa" : $"{what}, e tem a ver com {world.FindNpc(who)?.Name ?? "alguém que já partiu"}" : what;
    }
}
