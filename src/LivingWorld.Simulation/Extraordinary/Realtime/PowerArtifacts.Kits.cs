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

    internal static long? ItemBorne(WorldState world, NpcId id, string artifactId)
    {
        foreach (var state in world.PowerOrigins?.Artifacts ?? [])
            if (state.BearerId == id.Value && state.ArtifactId == artifactId) return state.ItemId;
        return null;
    }

    /// <summary>Quem porta agora o objeto de que há um só.</summary>
    internal static Npc? BearerOf(WorldState world, string artifactId)
    {
        foreach (var state in world.PowerOrigins?.Artifacts ?? [])
            if (state.ArtifactId == artifactId) return state.BearerId >= 0 ? world.FindNpc(new NpcId(state.BearerId)) : null;
        return null;
    }

    /// <summary>A peça muda de dono já, esteja na casa de alguém ou no chão. Devolve qual era; nulo se ela não existe mais ou ele já a tinha.</summary>
    internal static string? Pass(WorldState world, TickContext ctx, long itemId, Npc to)
    {
        if (to.Household is not { } home || world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ItemId == itemId) is not { } state || state.BearerId == to.Id.Value || RuleOf(world, state) is not { } rule) return null;
        state = Release(world, ctx, state, "perdeu");
        if (GroundOf(world, itemId) is { } ground) world.Invention!.RemoveLeaving(ground.Id);
        world.Invention!.LetGo(itemId);
        world.Invention.GiveItem(itemId, home.Value, to.City);
        state = state with { BearerId = to.Id.Value, SinceTick = ctx.CurrentTick };
        Put(world, state);
        if (ItemOf(world, itemId) is { } piece) Bind(world, ctx, state, rule, piece, opening: false);
        return rule.Id;
    }

    /// <summary>A peça dela se parte e some, com o que dava.</summary>
    internal static void Break(WorldState world, TickContext ctx, Npc npc, string artifactId)
    {
        if (world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.BearerId == npc.Id.Value && a.ArtifactId == artifactId) is not { } state) return;
        Release(world, ctx, state, "partiu");
        Remove(world, state.ItemId);
    }
}
