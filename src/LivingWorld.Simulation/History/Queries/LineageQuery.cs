using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Queries;

/// <summary>Reconstrói linhagem a partir do esqueleto — nunca tabela
/// paralela.</summary>
public static class LineageQuery
{
    public static Result<Lineage> ReconstructFrom(NpcId descendant, WorldState world)
    {
        var npc = world.FindNpc(descendant);
        if (npc is null)
            return Result<Lineage>.Fail("npc_not_found");

        var generations = new List<LineageGeneration>();
        var visited = new HashSet<long>();
        var current = npc;

        while (true)
        {
            if (!visited.Add(current.Id.Value))
                return Result<Lineage>.Fail("cycle_detected");

            long? birthTick = FindFactTick(world, current.Id, WorldEventKind.Birth);
            long? deathTick = FindFactTick(world, current.Id, WorldEventKind.Death)
                ?? FindFactTick(world, current.Id, WorldEventKind.Starvation)
                ?? FindFactTick(world, current.Id, WorldEventKind.Dehydration)
                ?? FindFactTick(world, current.Id, WorldEventKind.Exhaustion)
                ?? FindFactTick(world, current.Id, WorldEventKind.MaternalDeath)
                ?? FindFactTick(world, current.Id, WorldEventKind.Disease)
                ?? FindFactTick(world, current.Id, WorldEventKind.Accident)
                ?? FindFactTick(world, current.Id, WorldEventKind.OldAge);

            if (deathTick is long deadAt && HasPostDeathSkeletonEvent(world, current.Id, deadAt))
                return Result<Lineage>.Fail("post_death_event");

            if (deathTick is long death && birthTick is not long birth)
                return Result<Lineage>.Fail("death_without_birth");
            if (deathTick is long d && birthTick is long b && b >= d)
                return Result<Lineage>.Fail("birth_not_before_death");

            generations.Add(new LineageGeneration(current.Id, current.MotherId, current.FatherId, birthTick, deathTick));

            var nextId = current.MotherId ?? current.FatherId;
            if (nextId is null)
                break;

            var parent = world.FindNpc(nextId.Value);
            if (parent is null)
                return Result<Lineage>.Fail("hole_detected");

            current = parent;
        }

        return Result<Lineage>.Ok(new Lineage(descendant, generations));
    }

    internal static bool HasPostDeathSkeletonEvent(WorldState world, NpcId npcId, long deathTick) =>
        FactsOf(world, npcId).Any(f => f.Tick > deathTick && f.Kind != WorldEventKind.CompensatingCorrection);

    private static IEnumerable<Fact> FactsOf(WorldState world, NpcId npcId) =>
        world.HistoryIndex.ByEntity(npcId).Select(world.FindFact).OfType<Fact>();

    private static long? FindFactTick(WorldState world, NpcId npcId, WorldEventKind kind)
    {
        long? tick = null;
        foreach (var fact in FactsOf(world, npcId))
        {
            if (fact.Kind != kind)
                continue;
            tick = tick is null ? fact.Tick : Math.Min(tick.Value, fact.Tick);
        }
        return tick;
    }
}
