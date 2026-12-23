using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>Fila de despertar dos NPCs (AD-129, #152): um despertar pendente por NPC, sem objeto nem string por
/// agendamento. O estado é <c>NPC → (instante em milissegundos, sequência)</c> (ADR-0050); os baldes por hora de fecho
/// (<see cref="WorldMillis.ToHourCeiling"/>) só aceleram a coleta e cancelam de forma preguiçosa: reagendar não procura a
/// entrada antiga, que fica no balde e é descartada quando a hora chega (só vale a entrada cuja sequência é a registrada para
/// o NPC). Sequência é única e crescente, então cada balde fica em ordem crescente de sequência só com acréscimos no fim. Com
/// Δ = 1 h todo despertar cai na hora cheia e o balde é o tick inteiro, como antes.</summary>
internal sealed class NpcWakeQueue
{
    private readonly record struct Slot(long Ms, long Sequence);
    private readonly record struct Entry(long NpcId, long Sequence);

    // #525 (custo): o despertar de cada pessoa em páginas pelo id (vizinhos no id são vizinhos na memória): cada um é lido, tirado e posto
    // de novo a cada hora, e no dicionário eram três buscas espalhadas. Sequência 0: sem despertar (a guardada é a do agendamento mais um)
    private const int PageBits = 8;
    // A página em que ninguém mais tem despertar volta para a reserva: a fila ocupa pelos vivos, não por todo id já nascido.
    private Slot[]?[] _byNpc = [];
    private int[] _used = []; // despertares pendentes de cada página
    private readonly Stack<Slot[]> _sparePages = new();
    private const int MaxSparePages = 64;
    private int _count;
    private readonly Dictionary<long, List<Entry>> _byTick = new(); // hora de fecho → entradas

    // AD-197c: piso do instante mais cedo de cada balde, só dos instantes fora da hora cheia (só desce ao agendar; refeito ao coletar;
    // sem entrada, o piso é a própria hora de fecho). O tick fino dentro da hora pergunta "alguém vence já?" sem percorrer o balde.
    private readonly Dictionary<long, long> _earliest = new();

    // Baldes já esvaziados: reaproveitar a lista (e a capacidade dela) evita uma lista nova por hora simulada.
    private readonly Stack<List<Entry>> _spare = new();
    private const int MaxSpareBuckets = 8;

    public int Count => _count;

    /// <summary>Agenda (ou move) o despertar do NPC para o instante <paramref name="ms"/>. O anterior, se houver, deixa de
    /// valer.</summary>
    public void Schedule(long npcId, long ms, long sequence)
    {
        ref var mine = ref SlotOf(npcId);
        if (mine.Sequence == 0)
        {
            _count++;
            _used[npcId >> PageBits]++;
        }

        mine = new Slot(ms, sequence + 1);
        long key = WorldMillis.ToHourCeiling(ms);
        if (!_byTick.TryGetValue(key, out var bucket))
        {
            bucket = _spare.Count > 0 ? _spare.Pop() : [];
            _byTick[key] = bucket;
        }

        if (ms % WorldMillis.PerHour != 0) // na hora cheia o instante é o fim do balde: o piso padrão (de hora em hora, nada a guardar)
        {
            ref long earliest = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_earliest, key, out bool had);
            if (!had || ms < earliest) earliest = ms;
        }

        var entry = new Entry(npcId, sequence);
        if (bucket.Count == 0 || bucket[^1].Sequence < sequence)
        {
            bucket.Add(entry); // caminho normal: a sequência acabou de sair do contador
            return;
        }

        int lo = 0, hi = bucket.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (bucket[mid].Sequence < sequence) lo = mid + 1; else hi = mid;
        }
        bucket.Insert(lo, entry);
    }

    /// <summary>Remove os despertares da hora de <paramref name="nowMs"/> que já venceram (instante ≤ agora) e devolve os
    /// NPCs em <paramref name="npcIds"/> por sequência DECRESCENTE (último agendado primeiro).</summary>
    public void TakeDue(long nowMs, List<long> npcIds)
    {
        npcIds.Clear();
        long key = WorldMillis.ToHourCeiling(nowMs);
        if (!_byTick.TryGetValue(key, out var bucket)) return;
        if (nowMs < key * WorldMillis.PerHour && !(_earliest.TryGetValue(key, out long floor) && floor <= nowMs))
            return; // dentro da hora e ninguém vence ainda: só os instantes fora da hora cheia ficam em _earliest

        int pending = 0;
        long nextEarliest = long.MaxValue;
        for (int i = bucket.Count - 1; i >= 0; i--)
        {
            var entry = bucket[i];
            if (!IsCurrent(entry, out var slot)) continue;
            if (slot.Ms > nowMs)
            {
                pending++;
                if (slot.Ms < nextEarliest) nextEarliest = slot.Ms;
                continue;
            }
            Release(entry.NpcId);
            npcIds.Add(entry.NpcId);
        }

        if (pending > 0)
        {
            // ainda há quem acorde mais tarde nesta hora (Δ menor que a hora): fica só o que vale, na mesma ordem
            bucket.RemoveAll(e => !IsCurrent(e, out _));
            if (nextEarliest % WorldMillis.PerHour != 0) _earliest[key] = nextEarliest;
            else _earliest.Remove(key);
            return;
        }

        _byTick.Remove(key);
        _earliest.Remove(key);
        bucket.Clear();
        if (_spare.Count < MaxSpareBuckets) _spare.Push(bucket);
    }

    /// <summary>Os NPCs que acordariam em <paramref name="nowMs"/>, na ordem de <see cref="TakeDue"/>, sem removê-los.</summary>
    public IReadOnlyList<long> PeekDue(long nowMs)
    {
        var result = new List<long>();
        if (!_byTick.TryGetValue(WorldMillis.ToHourCeiling(nowMs), out var bucket)) return result;
        for (int i = bucket.Count - 1; i >= 0; i--)
            if (IsCurrent(bucket[i], out var slot) && slot.Ms <= nowMs) result.Add(bucket[i].NpcId);
        return result;
    }

    /// <summary>Instante (milissegundos) do despertar pendente do NPC, ou nulo.</summary>
    public long? MsOf(long npcId) => TryGet(npcId, out var slot) ? slot.Ms : null;

    /// <summary>Estado canônico: um despertar por NPC, em ordem crescente de id.</summary>
    public IReadOnlyList<PendingNpcWake> Snapshot()
    {
        var result = new List<PendingNpcWake>(_count);
        for (int page = 0; page < _byNpc.Length; page++)
        {
            if (_byNpc[page] is not { } slots) continue;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i].Sequence != 0) result.Add(new PendingNpcWake(((long)page << PageBits) + i, slots[i].Ms, slots[i].Sequence - 1));
        }
        return result;
    }

    /// <summary>Reidrata do snapshot. Em ordem de sequência, para que um NPC repetido (snapshot antigo) fique com o
    /// agendamento mais recente, como ficaria se tivesse seguido rodando.</summary>
    public void Restore(IEnumerable<PendingNpcWake> wakes)
    {
        foreach (var wake in wakes.OrderBy(w => w.Sequence).ThenBy(w => w.NpcId))
            Schedule(wake.NpcId, wake.TargetMs, wake.Sequence);
    }

    /// <summary>A entrada vale se é o agendamento registrado do NPC (a sequência é única por agendamento).</summary>
    private bool IsCurrent(Entry entry, out Slot slot) =>
        TryGet(entry.NpcId, out slot) && slot.Sequence == entry.Sequence + 1;

    private bool TryGet(long npcId, out Slot slot)
    {
        long page = npcId >> PageBits;
        slot = (ulong)page < (ulong)_byNpc.Length && _byNpc[page] is { } slots ? slots[npcId & ((1 << PageBits) - 1)] : default;
        return slot.Sequence != 0;
    }

    /// <summary>Páginas de memória em uso, sem a reserva (para testes).</summary>
    internal int PageCount => _byNpc.Count(page => page is not null);

    private ref Slot SlotOf(long npcId)
    {
        int page = checked((int)(npcId >> PageBits));
        if (page >= _byNpc.Length)
        {
            int length = Math.Max(page + 1, _byNpc.Length * 2);
            Array.Resize(ref _byNpc, length);
            Array.Resize(ref _used, length);
        }

        var slots = _byNpc[page] ??= _sparePages.Count > 0 ? _sparePages.Pop() : new Slot[1 << PageBits];
        return ref slots[npcId & ((1 << PageBits) - 1)];
    }

    /// <summary>Tira o despertar do NPC (que existe); a página que ficou sem nenhum está toda zerada e vai para a reserva.</summary>
    private void Release(long npcId)
    {
        int page = (int)(npcId >> PageBits);
        var slots = _byNpc[page]!;
        slots[npcId & ((1 << PageBits) - 1)] = default;
        _count--;
        if (--_used[page] > 0) return;
        _byNpc[page] = null;
        if (_sparePages.Count < MaxSparePages) _sparePages.Push(slots);
    }
}
