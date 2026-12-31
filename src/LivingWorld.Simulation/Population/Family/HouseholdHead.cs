using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Quem chefia a casa depois que alguém sai (#192). O domínio passa a chefia ao menor id que sobra; aqui, onde se sabe quem
/// serve, o criado só chefia se não sobrou ninguém da família: aluguel, mudança e conserto saem em nome dela.</summary>
internal static class HouseholdHead
{
    public static void Leave(WorldState world, Household home, Npc npc)
    {
        home.RemoveMember(npc.Id);
        if (home.IsEmpty || world.FindNpc(home.Head) is not { Service: not null }) return;
        NpcId? next = null;
        foreach (var id in home.Members)
            if ((next is not { } best || id.Value < best.Value) && world.FindNpc(id) is { IsAlive: true, Service: null }) next = id;
        if (next is { } head) home.PassHeadTo(head);
    }
}
