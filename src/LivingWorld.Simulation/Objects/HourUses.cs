using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#412: os usos de peça que acabaram neste tick de hora cheia, e quando. O cuidado emendado começa num instante da hora que passou, e a tarefa de quem usou a peça antes dele já não está no corpo: sem isto o
/// casal ficava no mesmo banheiro trancado ao mesmo tempo (um no banho das 23:05 às 23:20, a outra no vaso às 23:03). Só vale dentro do tick: o próximo começa vazio, então não é estado do mundo nem entra em
/// snapshot ou hash.</summary>
internal sealed class HourUses
{
    private readonly List<(long Building, int Piece, string Use, long Who, long StartMs, long EndMs)> _ended = [];
    private long _tickMs = long.MinValue;

    /// <summary>Os usos que acabaram no tick <paramref name="now"/> (o teste confere que ninguém divide o banheiro trancado).</summary>
    public IReadOnlyList<(long Building, int Piece, string Use, long Who, long StartMs, long EndMs)> EndedAt(long now) => _tickMs == now ? _ended : [];

    /// <summary>O uso de <paramref name="npc"/> acabou em <paramref name="endMs"/>, dentro da hora que passou.</summary>
    public void Note(Npc npc, BodyTask task, long endMs, long now)
    {
        if (_tickMs != now) { _ended.Clear(); _tickMs = now; }
        if (task.Use is { } use && endMs > now - WorldMillis.PerHour) _ended.Add((task.Building, task.Piece, use, npc.Id.Value, task.StartedAtMs, endMs));
    }

    /// <summary>De quando em diante, a partir de <paramref name="freeMs"/>, o uso <paramref name="task"/> pode ter começado: depois de quem ocupou a mesma peça e de quem esteve no mesmo cômodo num uso privado (ou em
    /// qualquer uso, se este é o privado).</summary>
    public long StartMs(WorldState world, Npc npc, BodyTask task, long freeMs, long now)
    {
        if (task.Use is not { } useId) return freeMs;
        // #922: quem usa o cômodo desde a hora cheia passada e ainda não foi assentado neste tick (o fim dele vem depois na fila) também conta
        long start = ObjectUsage.Resolve(world, task.Building, task.Piece, useId).Value is { } wanted ? Doors.TurnMs(world, npc, wanted, freeMs) : freeMs;
        if (_tickMs != now) return start;
        UseTarget? mine = null;
        foreach (var (building, piece, use, who, _, endMs) in _ended)
        {
            if (building != task.Building || who == npc.Id.Value || endMs <= start) continue;
            mine ??= ObjectUsage.Resolve(world, task.Building, task.Piece, useId).Value;
            if (mine is null) return start;
            if (ObjectUsage.Resolve(world, building, piece, use) is not { IsSuccess: true, Value: { } other }) continue;
            if (piece == task.Piece && mine.Use.Occupies && other.Use.Occupies || Doors.PrivateTogether(world, mine, other)) start = endMs;
        }

        // #468: o uso de quem ainda não foi atendido neste tick (acaba dentro da hora, mas só entra na lista quando a vez dele chegar)
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return start;
        foreach (var id in home.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true, BodyTask: { Action: ObjectUsage.Action, Doing: true, Use: { } use } open } || open.Building != task.Building || open.UntilMs <= start || open.UntilMs > now)
                continue;
            mine ??= ObjectUsage.Resolve(world, task.Building, task.Piece, useId).Value;
            if (mine is null) return start;
            if (ObjectUsage.Resolve(world, open.Building, open.Piece, use) is not { IsSuccess: true, Value: { } other }) continue;
            if (open.Piece == task.Piece && mine.Use.Occupies && other.Use.Occupies || Doors.PrivateTogether(world, mine, other)) start = open.UntilMs;
        }

        return start;
    }
}
