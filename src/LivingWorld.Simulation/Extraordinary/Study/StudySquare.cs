using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o largo de cada um: o da cidade ou, para quem mora num lugar escondido que tem o seu, o de lá. É aonde se vai ver gente.</summary>
internal static class StudySquare
{
    internal static CellCoord? Of(WorldState world, Npc npc)
    {
        if (world.PowerStudy is not null && world.Extraordinary?.Study?.Hidden is { Count: > 0 } hidden && npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home)
            for (int i = 0; i < hidden.Count; i++)
                if (hidden[i].Meet is { } meet && hidden[i].Has(home.Location)) return meet;
        return world.FindCity(npc.City)?.Location;
    }
}
