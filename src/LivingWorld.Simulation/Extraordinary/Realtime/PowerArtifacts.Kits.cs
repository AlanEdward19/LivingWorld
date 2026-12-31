using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// #1371: a peça que cada um do povo tem (varinha, vassoura) é um objeto como os outros, só que com dono certo desde o começo.
public static partial class PowerArtifacts
{
    /// <summary>A pessoa porta um objeto deste id (na mão ou em casa, não caído)?</summary>
    internal static bool Bears(WorldState world, NpcId id, string artifactId)
    {
        if (world.PowerOrigins is not { } origins) return false;
        foreach (var state in origins.Artifacts)
            if (state.BearerId == id.Value && state.ArtifactId == artifactId) return true;
        return false;
    }

    /// <summary>Faz a peça e a entrega a esta pessoa, já com o que ela dá.</summary>
    internal static void Give(WorldState world, TickContext ctx, Npc npc, string artifactId, bool opening)
    {
        if (world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == artifactId) is not { } rule || npc.Household is not { } home) return;
        long item = Add(world, ctx, rule, home.Value, npc.City, -1);
        var state = world.PowerOrigins!.Artifacts.First(a => a.ItemId == item) with { BearerId = npc.Id.Value, SinceTick = ctx.CurrentTick };
        Put(world, state);
        if (!opening && ItemOf(world, item) is { } piece) Bind(world, ctx, state, rule, piece, opening: false);
    }

    /// <summary>A peça dela se parte e some, com o que dava.</summary>
    internal static void Break(WorldState world, TickContext ctx, Npc npc, string artifactId)
    {
        if (world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.BearerId == npc.Id.Value && a.ArtifactId == artifactId) is not { } state) return;
        Release(world, ctx, state, "partiu");
        Remove(world, state.ItemId);
    }
}
