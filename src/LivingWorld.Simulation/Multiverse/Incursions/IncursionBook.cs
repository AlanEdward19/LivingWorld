using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>Um lado da colisão: o universo e onde os dois mundos se tocam nele (nulo até ser conhecido).</summary>
public sealed record IncursionSide(Guid Universe, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? Spot = null);

/// <summary>Um jogador do universo que acaba, até retomar o corpo com que chegou ao refúgio. <paramref name="Mode"/> nulo: é o personagem dele, que ele não conduzia então.
/// <paramref name="CrossingId"/>: a travessia do corpo, quando ele parte. <paramref name="Away"/>: o dono estava fora do jogo, e o personagem fora do mundo.</summary>
public sealed record IncursionRider(string PlayerId, NpcId Body, bool Own, bool Away,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PossessionMode? Mode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CrossingId = null);

/// <summary>Uma incursão no registro (ADR-0069): evento dos dois universos, nunca fusão de linhas. As datas são do tempo decorrido do multiverso;
/// a data local sai do relógio de cada lado. <paramref name="Stages"/> é a cópia do dado que valia quando começou.</summary>
/// <param name="Force">A força que a causa sustenta enquanto existe.</param>
/// <param name="Pressure">O desgaste dos dois quando começou.</param>
/// <param name="CauseUniverse">Onde está a causa (nulo = de fora dos mundos).</param>
/// <param name="Riders">Quem joga e ainda não retomou o corpo no refúgio (nulo = ninguém): é o que se cumpre depois de uma queda.</param>
/// <param name="SettledElapsedMs">Quando o desfecho foi decidido, com um universo a acabar: dali até <see cref="Over"/> ele acaba ao lado do aberto.</param>
public sealed record IncursionRecord(
    string Id, IncursionSide A, IncursionSide B, string CauseId, IncursionCauseKind CauseKind, double Force, double Pressure,
    long StartElapsedMs, long DeadlineElapsedMs, IReadOnlyList<IncursionStage> Stages, bool SharedOrigin, long JournalId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CauseUniverse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? CauseNpc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CauseName = null,
    double Mended = 0, double Studied = 0, bool CauseGone = false, int StagesTold = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OutcomeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IncursionOutcomeKind? Outcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Lost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EndedElapsedMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IncursionRider>? Riders = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? SettledElapsedMs = null)
{
    /// <summary>O que ainda junta os dois: a causa (enquanto existe) e o desgaste, menos o que foi remendado e aprendido.</summary>
    [JsonIgnore] public double Grip => Math.Max(0, (CauseGone ? 0 : Force) + Pressure - Mended - Studied);
    [JsonIgnore] public bool Over => EndedElapsedMs is not null;

    public bool Involves(Guid universe) => A.Universe == universe || B.Universe == universe;
    public Guid Other(Guid universe) => A.Universe == universe ? B.Universe : A.Universe;
    public IncursionSide Side(Guid universe) => A.Universe == universe ? A : B;

    /// <summary>A etapa em <paramref name="elapsedMs"/>; -1 antes de começar.</summary>
    public int StageAt(long elapsedMs, long dayMs) => elapsedMs < StartElapsedMs ? -1 : IncursionTimes.StageAt(Stages, elapsedMs - StartElapsedMs, dayMs);
}

public static class IncursionTimes
{
    public static int StageAt(IReadOnlyList<IncursionStage> stages, long sinceMs, long dayMs)
    {
        long end = 0;
        for (int i = 0; i < stages.Count; i++)
            if (sinceMs < (end += stages[i].Days * dayMs)) return i;
        return stages.Count - 1;
    }

    public static long LengthMs(IReadOnlyList<IncursionStage> stages, long dayMs) => stages.Sum(s => s.Days * dayMs);

    /// <summary>Quanto depois do começo a etapa <paramref name="stage"/> vira.</summary>
    public static long StartOf(IReadOnlyList<IncursionStage> stages, int stage, long dayMs) => stages.Take(stage).Sum(s => s.Days * dayMs);
}

/// <summary>Quanto do desgaste de um universo veio de cada causa: é daqui que sai a causa de uma fronteira que cede sozinha.</summary>
public sealed record WearShare(Guid Universe, string CauseId, double Amount);

/// <summary>Os atos de um universo que o livro já contou e nenhum save dele traz: se o save falhou, ele os vive de novo ao ser reaberto.</summary>
public sealed record UnsavedActs(Guid Universe, IReadOnlyList<IncursionDeed> Acts);

/// <summary>O livro das incursões de um multiverso, dentro do registro. Lógica pura: quem hospeda diz que dia é e aplica o que ele decide aos mundos.</summary>
public sealed class IncursionBook
{
    /// <summary>Incursões acabadas guardadas; as mais antigas saem primeiro (o diário e o save de cada lado seguem contando).</summary>
    public const int Kept = 200;

    private readonly List<IncursionRecord> _records;
    private readonly List<WearShare> _wear;
    private readonly List<UnsavedActs> _unsaved;

    public IncursionBook(long next = 1, long wornToEvent = 0, long healedToMs = 0, IReadOnlyList<IncursionRecord>? records = null, IReadOnlyList<WearShare>? wear = null,
        IReadOnlyList<UnsavedActs>? unsaved = null)
    {
        (Next, WornToEvent, HealedToMs) = (next, wornToEvent, healedToMs);
        _records = [.. records ?? []];
        _wear = [.. wear ?? []];
        _unsaved = [.. unsaved ?? []];
    }

    public long Next { get; private set; }
    /// <summary>Até que entrada do diário o desgaste já foi contado, e até quando o tempo já curou.</summary>
    public long WornToEvent { get; private set; }
    public long HealedToMs { get; private set; }
    public IReadOnlyList<IncursionRecord> Records => _records;
    public IReadOnlyList<WearShare> Wear => _wear;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<UnsavedActs>? Unsaved => _unsaved.Count == 0 ? null : _unsaved;

    /// <summary>O ato já foi contado, num dia que não chegou ao disco? Só o mesmo ato é o mesmo: quem abre o universo pode viver o dia de outro jeito, e o número volta a ser usado por outro. Quem abre de
    /// propósito um save anterior refaz atos que já estavam gravados: esses contam de novo.</summary>
    internal bool Counted(Guid universe, IncursionDeed deed) => _unsaved.Find(u => u.Universe == universe) is { } known && known.Acts.Contains(deed);

    /// <summary>O ato entrou na conta, e o save que o traz ainda não.</summary>
    internal void Count(Guid universe, IncursionDeed deed)
    {
        int at = _unsaved.FindIndex(u => u.Universe == universe);
        if (at < 0) _unsaved.Add(new UnsavedActs(universe, [deed]));
        else _unsaved[at] = _unsaved[at] with { Acts = [.. _unsaved[at].Acts, deed] };
    }

    /// <summary>O instante <paramref name="atMs"/> de <paramref name="universe"/> está no disco: o que veio antes dele ninguém revive, nem os atos que só o dia perdido teve. Ficam os de depois, os que o
    /// save traz ainda por entregar (<see cref="MultiverseState.Deeds"/>) e, num save fora da meia-noite, os do dia: ele corre ao lado do relógio, e o que ainda ia por entregar pode já ter sido entregue.</summary>
    internal void Saved(Guid universe, MultiverseState state, long atMs, long dayMs)
    {
        int at = _unsaved.FindIndex(u => u.Universe == universe);
        if (at < 0) return;
        long since = atMs % dayMs == 0 ? long.MaxValue : atMs - atMs % dayMs;
        var left = _unsaved[at].Acts.Where(a => a.AtMs > atMs || a.AtMs >= since || (a.AtMs == atMs && a.Number > state.Acts) || state.Deeds?.Contains(a) == true).ToArray();
        if (left.Length > 0) _unsaved[at] = _unsaved[at] with { Acts = left };
        else _unsaved.RemoveAt(at);
    }

    public IncursionRecord? Find(string id) => _records.Find(r => r.Id == id);
    public IncursionRecord? OngoingOf(Guid universe) => _records.Find(r => !r.Over && r.Involves(universe));

    internal void Put(IncursionRecord record)
    {
        int at = _records.FindIndex(r => r.Id == record.Id);
        if (at >= 0) _records[at] = record;
        else _records.Add(record);
        while (_records.Count > Kept && _records.FindIndex(r => r.Over) is >= 0 and var old) _records.RemoveAt(old);
    }

    /// <summary>Todos os que jogavam retomaram o corpo: nada mais a cumprir.</summary>
    public void Seated(string id)
    {
        if (Find(id) is { } record) Put(record with { Riders = null });
    }

    internal string TakeId() => $"incursion-{Next++}";

    /// <summary>Soma desgaste a um universo, com quem o causou.</summary>
    public void WearOut(MultiverseRegistry registry, Guid universe, string causeId, double amount)
    {
        if (amount <= 0 || registry.Find(universe) is not { Ended: null } record) return;
        double added = Math.Min(amount, 1 - record.Strain);
        if (added <= 0) return;
        registry.Strain(universe, record.Strain + added);
        int at = _wear.FindIndex(w => w.Universe == universe && w.CauseId == causeId);
        if (at >= 0) _wear[at] = _wear[at] with { Amount = _wear[at].Amount + added };
        else _wear.Add(new WearShare(universe, causeId, added));
    }

    /// <summary>O desgaste novo do diário e o que o tempo curou desde a última conta. Custa uma passada nos universos por dia.</summary>
    public void Catch(MultiverseRegistry registry, IncursionRules rules, long yearMs)
    {
        if (HealedToMs > 0 && registry.ElapsedMs > HealedToMs)
        {
            double healed = rules.RecoverPerYear * (registry.ElapsedMs - HealedToMs) / yearMs;
            for (int i = _wear.Count - 1; i >= 0; i--)
            {
                if (registry.Find(_wear[i].Universe) is not { Strain: > 0 } worn) { _wear.RemoveAt(i); continue; }
                double left = _wear[i].Amount * Math.Max(0, 1 - healed / worn.Strain);
                if (left < 1e-9) _wear.RemoveAt(i); else _wear[i] = _wear[i] with { Amount = left };
            }
            foreach (var universe in registry.Universes)
                if (universe.Strain > 0 && universe.Ended is null) registry.Strain(universe.Id, universe.Strain - healed);
        }
        HealedToMs = Math.Max(HealedToMs, registry.ElapsedMs);
        if (registry.NextEvent - 1 <= WornToEvent) return;
        for (int i = registry.Journal.Count - 1; i >= 0 && registry.Journal[i].Id > WornToEvent; i--)
            foreach (var cause in rules.Causes)
                if (cause.Acts is { } acts && acts.TryGetValue(registry.Journal[i].Kind, out double amount))
                    foreach (var universe in registry.Journal[i].Universes) WearOut(registry, universe, cause.Id, amount);
        WornToEvent = registry.NextEvent - 1;
    }

    /// <summary>A primeira virada de dia a partir de <paramref name="elapsedMs"/> num universo com este deslocamento: é só nela que o hospedeiro decide, então é ela a hora da colisão,
    /// mesmo quando a incursão começou no meio do dia.</summary>
    public static long TurnFrom(long elapsedMs, long offsetMs, long dayMs) => elapsedMs + (dayMs - (elapsedMs + offsetMs) % dayMs) % dayMs;

    public static double PressureOf(UniverseRecord a, UniverseRecord b) => (a.Strain + b.Strain) / 2;

    /// <summary>Quantos dias o universo parado vive hoje, em partes iguais, para chegar ao prazo devendo no máximo <see cref="IncursionDebt.WaitDays"/> (até <paramref name="most"/>); 0 = nada.
    /// No prazo, um número maior que 0 diz que ele ainda deve demais: a colisão espera.</summary>
    public static long DaysToLive(MultiverseRegistry registry, IncursionRecord record, Guid universe, IncursionRules rules, long dayMs, long most)
    {
        var parked = registry.Find(universe)!;
        long lived = parked.SimulatedToMs - parked.OffsetMs, now = registry.ElapsedMs;
        long over = Ceil(record.DeadlineElapsedMs - lived) - rules.Debt.WaitDays;
        if (over <= 0) return 0;
        long left = Ceil(record.DeadlineElapsedMs - now), owed = Math.Max(0, now - lived) / dayMs;
        if (left <= 0) return Math.Min(most, owed);
        long slice = Math.Max(rules.Debt.WaitDays, (over + left - 1) / left);
        return owed < slice ? 0 : Math.Min(most, slice);

        long Ceil(long ms) => ms <= 0 ? 0 : (ms + dayMs - 1) / dayMs;
    }

    /// <summary>Com a fatia de hoje, que o leva até <paramref name="today"/> (na data dele; vivida ou não), e <paramref name="slice"/> dias em cada virada antes do prazo, quem está parado ainda
    /// chega lá devendo mais do que a colisão aceita: ela esperaria. A resposta não muda quando a fatia de hoje acaba no meio do dia. Na véspera a folga já está dentro da fatia de hoje:
    /// o que ela não alcança ninguém mais vive, e qualquer sobra faz a colisão esperar.</summary>
    public static bool Owing(MultiverseRegistry registry, IncursionRecord record, IncursionRules rules, long dayMs, Func<Guid, long> slice, Func<Guid, long> today)
    {
        if (record.Over) return false;
        long turns = Math.Max(1, (record.DeadlineElapsedMs - registry.ElapsedMs + dayMs - 1) / dayMs) - 1;
        foreach (var side in new[] { record.A.Universe, record.B.Universe })
        {
            if (side == registry.ActiveId || registry.Find(side) is not { Ended: null } parked) continue;
            long lived = Math.Max(parked.SimulatedToMs, today(side));
            if (turns == 0 ? lived < TurnFrom(record.DeadlineElapsedMs, parked.OffsetMs, dayMs) + parked.OffsetMs
                : record.DeadlineElapsedMs - (lived - parked.OffsetMs) > (rules.Debt.WaitDays + turns * slice(side)) * dayMs) return true;
        }
        return false;
    }

    /// <summary>Quantos dias faltam para a colisão: até o prazo, ou até quem está parado alcançar o relógio com fatias de <paramref name="slice"/> dias, o que for mais longe.</summary>
    public static long DaysLeft(MultiverseRegistry registry, IncursionRecord record, IncursionRules rules, long dayMs, Func<Guid, long> slice)
    {
        if (record.Over) return 0;
        long days = Math.Max(0, record.DeadlineElapsedMs - registry.ElapsedMs + dayMs - 1) / dayMs;
        foreach (var side in new[] { record.A.Universe, record.B.Universe })
            if (side != registry.ActiveId && registry.Find(side) is { Ended: null } parked && registry.DebtMs(parked) / dayMs - rules.Debt.WaitDays is > 0 and var over)
                days = Math.Max(days, (over + slice(side) - 2) / (slice(side) - 1));
        return days;
    }

    /// <summary>Quem deve tempo demais só entra na conta se não houver outro.</summary>
    private static bool Late(MultiverseRegistry registry, UniverseRecord u, IncursionRules rules, long dayMs) => registry.DebtMs(u) > rules.Debt.MaxDays * dayMs;

    /// <summary>A fronteira mais gasta de <paramref name="universe"/>, se já passou do limiar (empate: a mais próxima, depois a seed). Nulo com incursão em curso.</summary>
    public UniverseRecord? Yielding(MultiverseRegistry registry, Guid universe, IncursionRules rules, long dayMs)
    {
        if (registry.Find(universe) is not { Ended: null } here || here.Strain <= 0 || OngoingOf(universe) is not null) return null;
        return Others(registry, here).Where(u => PressureOf(here, u) >= rules.Threshold).OrderBy(u => Late(registry, u, rules, dayMs)).ThenByDescending(u => PressureOf(here, u)).ThenBy(u => Distance(registry, here, u)).ThenBy(u => u.Seed).FirstOrDefault();
    }

    /// <summary>Com quem <paramref name="universe"/> colide quando alguém rasga a fronteira: o mais próximo que não esteja em outra.</summary>
    public UniverseRecord? Nearest(MultiverseRegistry registry, Guid universe, IncursionRules rules, long dayMs) => registry.Find(universe) is not { Ended: null } here || OngoingOf(universe) is not null ? null
        : Others(registry, here).OrderBy(u => Late(registry, u, rules, dayMs)).ThenBy(u => Distance(registry, here, u)).ThenBy(u => u.Seed).FirstOrDefault();

    private IEnumerable<UniverseRecord> Others(MultiverseRegistry registry, UniverseRecord here) =>
        registry.Universes.Where(u => u.Id != here.Id && u.Ended is null && OngoingOf(u.Id) is null);

    private static double Distance(MultiverseRegistry registry, UniverseRecord a, UniverseRecord b) =>
        registry.PositionOf(a).Zip(registry.PositionOf(b), (x, y) => (x - y) * (x - y)).Sum();

    /// <summary>A causa que mais gastou os dois (empate pelo id); nulo se nenhuma está escrita.</summary>
    public string? Blamed(Guid a, Guid b) => _wear.Where(w => w.Universe == a || w.Universe == b).GroupBy(w => w.CauseId)
        .OrderByDescending(g => g.Sum(w => w.Amount)).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;

    /// <summary>Começa uma incursão. Entra na história dos dois, com a causa.</summary>
    public IncursionRecord Start(MultiverseRegistry registry, IncursionRules rules, Guid here, Guid there, IncursionCause cause, long elapsedMs, long dayMs, double? force = null,
        Guid? causeUniverse = null, NpcId? causeNpc = null, string? causeName = null, CellCoord? spot = null)
    {
        var (a, b) = (registry.Find(here)!, registry.Find(there)!);
        long start = Math.Max(elapsedMs, registry.ElapsedMs);
        string id = TakeId();
        var evt = registry.Append("incursion.started", [here, there], $"{id}|{cause.Id}|{causeName}", [start + a.OffsetMs, start + b.OffsetMs]);
        bool shared = a.OriginSeed == b.OriginSeed;
        var record = new IncursionRecord(id, new IncursionSide(here, spot), new IncursionSide(there, shared ? spot : null), cause.Id, cause.Kind, force ?? cause.Force, PressureOf(a, b),
            start, start + IncursionTimes.LengthMs(rules.Stages, dayMs), rules.Stages, shared, evt.Id, causeUniverse, causeNpc, causeName);
        Put(record);
        return record;
    }

    /// <summary>Quem acaba, se um tiver de acabar: o menos estável; empatados, o lado da causa; depois a linha mais nova. O id do save não
    /// entra na conta: ele é sorteado por quem hospeda.</summary>
    public static Guid Weaker(MultiverseRegistry registry, IncursionRecord record)
    {
        var (a, b) = (registry.Find(record.A.Universe)!, registry.Find(record.B.Universe)!);
        if (Math.Abs(a.Strain - b.Strain) > 1e-9) return a.Strain > b.Strain ? a.Id : b.Id;
        return record.CauseUniverse ?? ((a.DivergeMs, a.Seed).CompareTo((b.DivergeMs, b.Seed)) > 0 ? a.Id : b.Id);
    }

    /// <summary>Fecha o registro: a data, o desfecho e a entrada nos dois lados, ligada à do começo.</summary>
    public IncursionRecord End(MultiverseRegistry registry, IncursionRules rules, IncursionRecord record, IncursionOutcomeRule outcome, long elapsedMs)
    {
        record = record with { OutcomeId = outcome.Id, Outcome = outcome.Kind, EndedElapsedMs = elapsedMs };
        Put(record);
        long At(Guid id) => elapsedMs + (registry.Find(id)?.OffsetMs ?? 0);
        registry.Append("incursion.ended", [record.A.Universe, record.B.Universe], $"{record.Id}|{outcome.Id}|{outcome.Kind}", [At(record.A.Universe), At(record.B.Universe)], record.JournalId);
        // a colisão gasta o que a juntou: a fronteira que se solta volta firme, com o que a cicatriz deixa
        foreach (var side in new[] { record.A.Universe, record.B.Universe })
        {
            _wear.RemoveAll(w => w.Universe == side);
            registry.Strain(side, 0);
            if (outcome.Kind == IncursionOutcomeKind.Scarred) WearOut(registry, side, record.CauseId, rules.ScarWear);
        }
        return record;
    }

    /// <summary>Um dos lados foi apagado por ordem: não há com que colidir.</summary>
    internal void Vanished(MultiverseRegistry registry, Guid gone)
    {
        _wear.RemoveAll(w => w.Universe == gone);
        _unsaved.RemoveAll(w => w.Universe == gone);
        for (int i = 0; i < _records.Count; i++)
            if (!_records[i].Over && _records[i].Involves(gone)) _records[i] = _records[i] with { OutcomeId = "gone", Outcome = IncursionOutcomeKind.Averted, EndedElapsedMs = registry.ElapsedMs };
    }
}
