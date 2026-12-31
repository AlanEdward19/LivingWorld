using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>A fuga de um universo que acaba (#691): todos partem no mesmo instante e chegam em levas, a hora e o tamanho no dado (<see cref="IncursionFlight"/>). A família não se divide.</summary>
public static class Exodus
{
    /// <summary>A ordem em que as famílias passam: primeiro quem está mais perto de onde os mundos se tocam (empate: a casa mais antiga).</summary>
    public static IReadOnlyList<IReadOnlyList<Npc>> InOrder(IReadOnlyList<IReadOnlyList<Npc>> families, WorldIncursion? rift)
    {
        if (rift is null) return families;
        long Near(Npc npc)
        {
            long dx = npc.CurrentLocation.X - rift.Spot.X, dy = npc.CurrentLocation.Y - rift.Spot.Y;
            return dx * dx + dy * dy;
        }
        return [.. families.Select((family, at) => (family, at)).OrderBy(f => f.family.Min(Near)).ThenBy(f => f.at).Select(f => f.family)];
    }

    /// <summary>Uma leva chega: os corpos, as casas, os laços com quem já veio, e o fato na história daqui, ligado à colisão que este mundo sentiu. <paramref name="flight"/>: o povo
    /// todo da fuga, chegado ou não.</summary>
    public static void Land(WorldState world, TickContext ctx, string incursion, int wave, string lost, IReadOnlyList<IReadOnlyList<TravelerCapsule>> families, IReadOnlyList<TravelerCapsule> flight)
    {
        var arriving = families.SelectMany(f => f).Where(c => Crossing.Here(world, c) is null).Select(c => c.CrossingId).ToHashSet(StringComparer.Ordinal);
        if (arriving.Count == 0) return; // já tinham chegado: uma queda repetiu a hora
        var bodies = Crossing.ArriveTogether(world, ctx, families, flight);
        var landed = families.Select(f => f.Where(c => arriving.Contains(c.CrossingId)).ToList()).Where(f => f.Count > 0).ToList();
        var ahead = landed[0].Select(c => world.FindNpc(bodies[c.CrossingId])!).OrderBy(n => n.BirthDate.TotalMilliseconds).ThenBy(n => n.Id.Value).First();
        ctx.LogEvent(WorldEventKind.RefugeesArrived, string.Create(CultureInfo.InvariantCulture, $"{ahead.Id.Value}|{incursion}|{wave + 1}|{arriving.Count}|{landed.Count}|{lost}"),
            IncursionSystem.SystemName, world.Multiverse!.Incursions?.FirstOrDefault(i => i.Id == incursion)?.EventId);
    }
}
