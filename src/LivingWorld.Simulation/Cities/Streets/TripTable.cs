namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>Quantas viagens cada par de células fez no mês. Um dicionário comum dobra de tamanho e copia tudo no tick em que enche: 0,5 MB de uma vez numa vila de
/// 1.000 pessoas (#158), de novo a cada salto da vila que cresce ou que volta de um save. Aqui as contas ficam em blocos que nunca mudam de lugar, e as listas de
/// busca se dividem uma por vez (espalhamento linear): nenhum tick paga mais que um bloco de cada.</summary>
internal sealed class TripTable
{
    private const int BlockBits = 9, Block = 1 << BlockBits, InBlock = Block - 1;

    private struct Entry
    {
        public long Key;
        public int Count;
        public int Next; // posição + 1 da próxima da mesma lista; 0 = fim
    }

    private readonly List<Entry[]> _entries = [];
    private readonly List<int[]> _heads = [new int[Block]]; // posição + 1 da primeira de cada lista; 0 = vazia
    private int _lists = Block; // quantas listas existem: cresce de uma em uma, até uma por par
    private int _mask = Block - 1;

    public int Count { get; private set; }

    private ref Entry At(int index) => ref _entries[index >> BlockBits][index & InBlock];

    private ref int Head(int list) => ref _heads[list >> BlockBits][list & InBlock];

    private static int Hash(long key) => (int)((ulong)(key * -7046029254386353131L) >> 33);

    private int ListOf(long key)
    {
        int list = Hash(key) & _mask;
        return list < _lists ? list : list & (_mask >> 1); // a lista que ainda não se dividiu
    }

    public void Add(long key, int count)
    {
        ref int head = ref Head(ListOf(key));
        for (int i = head; i != 0;)
        {
            ref var entry = ref At(i - 1);
            if (entry.Key == key)
            {
                entry.Count += count;
                return;
            }

            i = entry.Next;
        }

        if (Count >> BlockBits == _entries.Count) _entries.Add(new Entry[Block]);
        At(Count) = new Entry { Key = key, Count = count, Next = head };
        head = ++Count;
        if (Count > _lists) Split();
    }

    /// <summary>Mais uma lista, tirada de uma só das que existem.</summary>
    private void Split()
    {
        int fresh = _lists;
        if (fresh > _mask) _mask = 2 * _mask + 1;
        if (fresh >> BlockBits == _heads.Count) _heads.Add(new int[Block]);
        _lists++;
        int old = fresh & (_mask >> 1), i = Head(old);
        Head(old) = 0;
        while (i != 0)
        {
            ref var entry = ref At(i - 1);
            int next = entry.Next;
            ref int head = ref Head((Hash(entry.Key) & _mask) == fresh ? fresh : old);
            entry.Next = head;
            head = i;
            i = next;
        }
    }

    /// <summary>Os pares e as contas deles, em ordem de chave.</summary>
    public List<(long Key, int Count)> Sorted()
    {
        var all = new List<(long Key, int Count)>(Count);
        for (int i = 0; i < Count; i++) all.Add((At(i).Key, At(i).Count));
        all.Sort(static (a, b) => a.Key.CompareTo(b.Key)); // chave única: a ordem é uma só
        return all;
    }

    /// <summary>Esvazia e guarda os blocos para o mês seguinte.</summary>
    public void Clear()
    {
        Count = 0;
        foreach (var heads in _heads) Array.Clear(heads);
    }
}
