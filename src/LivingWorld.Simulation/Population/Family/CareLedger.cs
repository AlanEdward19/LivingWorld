using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Gestante ou parida (#151): entra na concepção, sai na perda ou no fim do resguardo. <see cref="Helper"/> é quem da casa
/// cobre a parte dela do último terço em diante.</summary>
public sealed class MotherCare
{
    public long Npc { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Helper { get; set; }
}

/// <summary>Quem largou o trabalho pesado pela capacidade do corpo (#151) e, se <see cref="Dependent"/>, precisa de alguém por perto.</summary>
public sealed class ElderCare
{
    public long Npc { get; set; }
    public long SinceTick { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dependent { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Caregiver { get; set; }

    /// <summary>Até quando não se procura outra vez um parente que acolha.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SearchAgainTick { get; set; }
}

/// <summary>Livro do cuidado da casa (#151), em ordem de pessoa: a pessoa entra e sai por evento (concepção, parto, queda da
/// capacidade) e só quem está aqui é olhado por dia. Canônico; nulo no mundo enquanto vazio.</summary>
public sealed class CareLedger
{
    public List<MotherCare> Mothers { get; init; } = [];
    public List<ElderCare> Elders { get; init; } = [];

    // derivado: quem cobre uma gestante e quem cuida de um velho, em ordem de id
    private long[]? _helpers, _caregivers;

    [JsonIgnore] public bool IsEmpty => Mothers.Count == 0 && Elders.Count == 0;

    public MotherCare? MotherOf(long npc)
    {
        int i = IndexOf(Mothers, npc, static m => m.Npc);
        return i >= 0 ? Mothers[i] : null;
    }

    public ElderCare? ElderOf(long npc)
    {
        int i = IndexOf(Elders, npc, static e => e.Npc);
        return i >= 0 ? Elders[i] : null;
    }

    public MotherCare EnsureMother(long npc)
    {
        int i = IndexOf(Mothers, npc, static m => m.Npc);
        if (i >= 0) return Mothers[i];
        var added = new MotherCare { Npc = npc };
        Mothers.Insert(~i, added);
        return added;
    }

    public ElderCare EnsureElder(long npc, long tick)
    {
        int i = IndexOf(Elders, npc, static e => e.Npc);
        if (i >= 0) return Elders[i];
        var added = new ElderCare { Npc = npc, SinceTick = tick };
        Elders.Insert(~i, added);
        return added;
    }

    public bool IsHelper(long npc) => Array.BinarySearch(_helpers ??= Sorted(Mothers, static m => m.Helper), npc) >= 0;

    public bool IsCaregiver(long npc) => Array.BinarySearch(_caregivers ??= Sorted(Elders, static e => e.Caregiver), npc) >= 0;

    /// <summary>Alguém entrou, saiu ou trocou de quem cuida: os índices derivados são refeitos na próxima pergunta.</summary>
    internal void Touch() => _helpers = _caregivers = null;

    private static long[] Sorted<T>(List<T> records, Func<T, long?> of)
    {
        int count = 0;
        foreach (var record in records)
            if (of(record) is not null) count++;
        if (count == 0) return [];
        var ids = new long[count];
        foreach (var record in records)
            if (of(record) is { } id) ids[--count] = id;
        Array.Sort(ids);
        return ids;
    }

    private static int IndexOf<T>(List<T> list, long npc, Func<T, long> id)
    {
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            long at = id(list[mid]);
            if (at == npc) return mid;
            if (at < npc) lo = mid + 1;
            else hi = mid - 1;
        }
        return ~lo;
    }
}
