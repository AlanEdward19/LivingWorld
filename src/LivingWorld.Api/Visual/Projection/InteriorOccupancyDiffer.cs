using LivingWorld.Domain.Shared;

namespace LivingWorld.Api.Visual.Projection;

/// <summary>Diferença entre dois <see cref="InteriorSnapshot.Occupants"/> — as
/// 4 transições do bullet do backend-gaps.md: entrar, mover (mesmo andar, célula diferente),
/// trocar andar, sair. Mudar só a ação (mesmo andar e célula) conta como `Moved`: o cliente anima pela ação. Bloco pronto para o transporte genérico de delta (ainda não
/// construído) consumir; isso só garante que a transição é *observável*, não constrói o
/// pipe de tempo real.</summary>
public sealed record InteriorOccupancyDelta(
    IReadOnlyList<InteriorOccupant> Entered,
    IReadOnlyList<InteriorOccupant> Moved,
    IReadOnlyList<InteriorOccupant> ChangedFloor,
    IReadOnlyList<NpcId> Exited);

public static class InteriorOccupancyDiffer
{
    public static InteriorOccupancyDelta Diff(IReadOnlyList<InteriorOccupant> before, IReadOnlyList<InteriorOccupant> after)
    {
        var beforeByNpc = before.ToDictionary(o => o.Npc);
        var afterByNpc = after.ToDictionary(o => o.Npc);

        var entered = after.Where(a => !beforeByNpc.ContainsKey(a.Npc)).ToArray();

        var changedFloor = after
            .Where(a => beforeByNpc.TryGetValue(a.Npc, out var b) && b.Floor != a.Floor)
            .ToArray();

        var moved = after
            .Where(a => beforeByNpc.TryGetValue(a.Npc, out var b) && b.Floor == a.Floor && (b.LocalCell != a.LocalCell || b.Action != a.Action || b.UsingObject != a.UsingObject || b.UsingUse != a.UsingUse || b.Social != a.Social || b.Thought != a.Thought || b.Mood != a.Mood || b.Body != a.Body || !SameSymptoms(b.Symptoms, a.Symptoms) || b.Outfit?.Kind != a.Outfit?.Kind || b.Outfit?.Condition != a.Outfit?.Condition || (b.Outfit?.Dirt >= 100) != (a.Outfit?.Dirt >= 100) || b.Outfit?.Outer?.Kind != a.Outfit?.Outer?.Kind || b.Outfit?.Outer?.Condition != a.Outfit?.Outer?.Condition || (b.Outfit?.Outer?.Dirt >= 100) != (a.Outfit?.Outer?.Dirt >= 100) || b.Power != a.Power)) // #320: cair, acudir e o sintoma que muda
            .ToArray();

        var exited = before.Where(b => !afterByNpc.ContainsKey(b.Npc)).Select(b => b.Npc).ToArray();

        return new InteriorOccupancyDelta(entered, moved, changedFloor, exited);
    }

    private static bool SameSymptoms(IReadOnlyList<LivingWorld.Simulation.Objects.SymptomReading>? a, IReadOnlyList<LivingWorld.Simulation.Objects.SymptomReading>? b) =>
        a is null ? b is null : b is not null && a.SequenceEqual(b);
}
