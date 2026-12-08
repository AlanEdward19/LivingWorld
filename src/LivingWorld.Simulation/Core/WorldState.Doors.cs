using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as portas fora do estado de partida (#325).
public sealed partial class WorldState
{
    /// <summary>As portas abertas, fechadas ou trancadas fora do estado de partida do dado. Nulo enquanto nenhuma mudou: omitido do snapshot e do hash (o mundo sem porta mexida fica idêntico ao de antes).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DoorLedger? DoorStates { get; private set; }

    /// <summary>Grava o estado da porta (<paramref name="start"/> é o de partida: voltar a ele tira a marca); devolve se mudou. Marca o hash como sujo.</summary>
    internal bool SetDoor(DoorMark mark, int start)
    {
        if (mark.State == start && DoorStates is null) return false;
        DoorStates ??= new DoorLedger();
        bool changed = DoorStates.Set(mark, start);
        if (DoorStates.Marks.Count == 0) DoorStates = null;
        if (changed) CanonicalHashCache.MarkPropertyDirty(nameof(DoorStates));
        return changed;
    }

    /// <summary>Quem bateu na porta fechada fica nela (bate uma vez por fechamento).</summary>
    internal void NoteKnock(DoorMark mark, long who)
    {
        (mark.Knocks ??= []).Add(who);
        CanonicalHashCache.MarkPropertyDirty(nameof(DoorStates));
    }

    /// <summary>Restaura do snapshot; sem nenhuma porta mexida, volta a nulo.</summary>
    internal void RestoreDoors(DoorLedger? ledger)
    {
        DoorStates = ledger is { Marks.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(DoorStates));
    }
}
