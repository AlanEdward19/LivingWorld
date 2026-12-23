using System.Collections;

namespace LivingWorld.Simulation.Careers;

/// <summary>#147: os lugares de ver gente que cada um lembra (<see cref="OutingSeen"/>), guardados por pessoa. Era uma lista só, ordenada: cada ida e volta empurrava a lembrança do mundo
/// inteiro (10% do tick em 1000 pessoas). Percorrido, dá a mesma ordem de antes (pessoa, X, Y): o snapshot e o hash são os mesmos.</summary>
public sealed class OutingBook : ICollection<OutingSeen>
{
    /// <summary>As lembranças de uma pessoa, sem ordem. <see cref="QuietUntilMs"/>: até lá nada nelas muda sozinho (ninguém espera e nenhuma vence); quem mexe zera.</summary>
    internal sealed class Memory
    {
        public List<OutingSeen> Seen { get; } = [];
        public long QuietUntilMs { get; set; }
    }

    private readonly Dictionary<long, Memory> _byNpc = [];

    public int Count { get; private set; }

    public bool IsReadOnly => false;

    /// <summary>As lembranças da pessoa, ou nulo. Só se lê: quem tira ou põe passa por <see cref="RemoveAt"/> e <see cref="Add"/>.</summary>
    internal Memory? Of(long npc) => _byNpc.GetValueOrDefault(npc);

    public void Add(OutingSeen item)
    {
        if (!_byNpc.TryGetValue(item.Npc, out var own)) _byNpc[item.Npc] = own = new Memory();
        own.Seen.Add(item);
        own.QuietUntilMs = 0;
        Count++;
    }

    /// <summary>Tira a lembrança <paramref name="index"/> de <paramref name="own"/>; a última toma o lugar dela (nada se empurra), então quem percorre vai do fim para o começo.</summary>
    internal void RemoveAt(Memory own, int index)
    {
        own.Seen[index] = own.Seen[^1];
        own.Seen.RemoveAt(own.Seen.Count - 1);
        Count--;
    }

    /// <summary>#156: esquece tudo de uma pessoa (quem saiu do mundo). Falso se ela não lembrava de nada.</summary>
    internal bool Forget(long npc)
    {
        if (!_byNpc.Remove(npc, out var own)) return false;
        Count -= own.Seen.Count;
        return own.Seen.Count > 0;
    }

    public bool Remove(OutingSeen item)
    {
        if (Of(item.Npc) is not { } own || own.Seen.IndexOf(item) is not (>= 0 and var index)) return false;
        RemoveAt(own, index);
        return true;
    }

    public void Clear()
    {
        _byNpc.Clear();
        Count = 0;
    }

    public bool Contains(OutingSeen item) => Of(item.Npc)?.Seen.Contains(item) == true;

    public void CopyTo(OutingSeen[] array, int arrayIndex)
    {
        foreach (var seen in this) array[arrayIndex++] = seen;
    }

    public IEnumerator<OutingSeen> GetEnumerator()
    {
        var all = new List<OutingSeen>(Count);
        foreach (var own in _byNpc.Values) all.AddRange(own.Seen);
        all.Sort(static (a, b) => a.Npc != b.Npc ? a.Npc.CompareTo(b.Npc) : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y)); // uma por pessoa e lugar: sem empate
        return all.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
