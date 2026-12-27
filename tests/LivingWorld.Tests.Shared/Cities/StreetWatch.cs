using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#594/#606: quem está andando na rua agora, visto de fora.</summary>
public static class StreetWatch
{
    /// <summary>Quantos estão no meio de uma perna de viagem (saíram, ainda não chegaram, destino diferente da origem).</summary>
    public static int Walking(WorldState world)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        int n = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to && to != npc.CurrentLocation
                && npc.ActionStartedAtMs < now && now < npc.TravelLegEndMs)
                n++;
        return n;
    }
}
