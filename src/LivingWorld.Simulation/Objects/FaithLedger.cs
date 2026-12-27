using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Objects;

/// <summary>#305: quanto o que a pessoa viveu deslocou a fé dela do que o caráter pede (<c>Points</c>, com sinal) e em que instante (<c>AtMs</c>): o caminho de volta sai do dado na leitura.</summary>
public sealed class FaithShift
{
    public long Npc { get; set; }
    public double Points { get; set; }
    public long AtMs { get; set; }
}

/// <summary>#305: a fé vivida no mundo, por pessoa em ordem de id, e a conta das práticas (<c>Tally</c>: prática → vezes). Nulo no mundo sem o bloco <c>Faith</c> ou enquanto ninguém praticou nada: fora do snapshot e do hash.</summary>
public sealed class FaithLedger
{
    public List<FaithShift> Shifts { get; set; } = [];
    public SortedDictionary<string, long> Tally { get; set; } = new(StringComparer.Ordinal);

    public FaithShift? Of(long npc)
    {
        int at = Index(npc);
        return at >= 0 ? Shifts[at] : null;
    }

    internal FaithShift Ensure(long npc)
    {
        int at = Index(npc);
        if (at >= 0) return Shifts[at];
        var fresh = new FaithShift { Npc = npc };
        Shifts.Insert(~at, fresh);
        return fresh;
    }

    /// <summary>Quem morreu sai do livro (a conta das práticas fica). Verdadeiro se estava nele.</summary>
    internal bool Forget(long npc)
    {
        int at = Index(npc);
        if (at < 0) return false;
        Shifts.RemoveAt(at);
        return true;
    }

    private int Index(long npc)
    {
        int low = 0, high = Shifts.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (Shifts[mid].Npc == npc) return mid;
            if (Shifts[mid].Npc < npc) low = mid + 1;
            else high = mid - 1;
        }

        return ~low;
    }

    [JsonIgnore] public bool IsEmpty => Shifts.Count == 0 && Tally.Count == 0;
}
