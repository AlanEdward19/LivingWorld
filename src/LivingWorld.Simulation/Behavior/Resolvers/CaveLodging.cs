using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Resolvers;

/// <summary>#308: o lugar de quem dorme na gruta. Cada lugar é de uma pessoa: quem já está nele (ou a caminho) fica com ele; quem chega pega
/// o primeiro vago da gruta mais perto, a partir do que o id lhe dá; lotada, a seguinte ao alcance. Só lê o mundo; não reserva nada: se dois
/// chegam ao mesmo lugar, o de id menor fica (ou quem já dorme) e o outro passa ao vago seguinte, já lá dentro.</summary>
internal static class CaveLodging
{
    /// <summary>O lugar vago para a pessoa até <paramref name="reachM"/> metros; nulo sem gruta ao alcance ou com todas cheias.</summary>
    internal static CellCoord? BedFor(WorldState world, Npc npc, MapGeology g, double reachM)
    {
        var at = npc.CurrentLocation;
        if (g.BedAt(at) is not null && IsFree(world, npc, at)) return at;
        if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } heading && g.BedAt(heading) is not null && IsFree(world, npc, heading)) return heading;

        double reach = reachM / WorldScale.CellMeters;
        long limit = (long)(reach * reach), after = -1;
        int afterIndex = -1;
        var caves = g.Caves;
        while (true)
        {
            // a próxima gruta em ordem de distância (empate: a ordem das bocas), sem ordenar nem alocar
            int next = -1;
            long best = long.MaxValue;
            for (int i = 0; i < caves.Length; i++)
            {
                long dx = caves[i].Mouth.X - at.X, dy = caves[i].Mouth.Y - at.Y, d = dx * dx + dy * dy;
                if (d > limit || d < after || (d == after && i <= afterIndex) || d >= best) continue;
                best = d;
                next = i;
            }
            if (next < 0) return null;
            var beds = caves[next].Beds;
            for (int i = 0; i < beds.Length; i++)
            {
                var bed = beds[(int)((npc.Id.Value + i) % beds.Length)];
                if (IsFree(world, npc, bed)) return bed;
            }
            after = best;
            afterIndex = next;
        }
    }

    /// <summary>Ninguém mais está no lugar; se há mais de um, ele é de quem já dorme ali; se ninguém dorme, do de id menor.</summary>
    private static bool IsFree(WorldState world, Npc npc, CellCoord bed)
    {
        if (LivingWorld.Simulation.Cities.BuildingGroundIndex.Covered(world, bed)) return false; // a célula é da casa de cima, não da gruta
        var there = world.AliveNpcIndex.LocatedAt(bed);
        bool mine = npc.CurrentLocation == bed;
        bool asleep = npc.CurrentAction == ActionType.Sleep;
        for (int i = 0; i < there.Count; i++)
        {
            var other = there[i];
            if (other.Id == npc.Id) continue;
            if (!mine || (other.CurrentAction == ActionType.Sleep) is var sleeping && (sleeping == asleep ? other.Id.Value < npc.Id.Value : sleeping)) return false;
        }
        return true;
    }
}
