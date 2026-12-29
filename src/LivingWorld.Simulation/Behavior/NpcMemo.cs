using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Behavior;

/// <summary>#147 (custo): o que a decisão já calculou desta pessoa e segue valendo (o passeio do bloco). Fica na própria pessoa, sem tabela
/// por id; é da thread que o fez, então a inspeção em outra thread refaz o dela e não mexe no da simulação. Derivado: fora do snapshot e do hash.</summary>
internal sealed class NpcMemo
{
    private readonly int _thread = Environment.CurrentManagedThreadId;

    public long StrollKey = long.MinValue;
    public CellCoord StrollFrom;
    public object? StrollCover;
    public StreetRules? StrollRules;
    public CellCoord? Stroll;

    public static NpcMemo Of(Npc npc)
    {
        if (npc.Memo is NpcMemo own && own._thread == Environment.CurrentManagedThreadId) return own;
        var fresh = new NpcMemo();
        npc.Memo = fresh;
        return fresh;
    }
}
