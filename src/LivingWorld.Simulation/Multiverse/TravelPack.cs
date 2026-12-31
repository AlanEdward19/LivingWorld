using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1031: o lanche e a água que a pessoa leva consigo (<see cref="Hands.Pack"/>) vão com ela. O que ficou pousado em casa é da casa, e fica. Sai da conta de um mundo e entra na do outro
/// uma vez só; onde o recurso não existe, ou não há o que o carregue, fica para trás e é dito.</summary>
internal static class TravelPack
{
    /// <summary>Tira do mundo o que ia no bolso ou no recipiente; nulo = não levava nada.</summary>
    internal static IReadOnlyList<DimensionalPocketEntry>? Take(WorldState world, Npc npc)
    {
        if (world.Invention is not { Carried.Count: > 0 } ledger) return null;
        List<DimensionalPocketEntry>? taken = null;
        foreach (var load in ledger.Carried)
            if (load.NpcId == npc.Id.Value && load.Owner == Hands.Pack) (taken ??= []).Add(new DimensionalPocketEntry(load.ResourceId, load.Quantity));
        foreach (var (resource, quantity) in taken ?? [])
        {
            ledger.Carry(npc.Id.Value, resource, -(int)quantity);
            world.RecordResourceConsumed(new ResourceType(resource), quantity);
        }
        return taken;
    }

    internal static void Give(WorldState world, Npc body, TravelerCapsule capsule, List<LeftBehind> lost)
    {
        if (capsule.Pack is not { } pack) return;
        bool same = TravelerBody.SameWords(world, capsule);
        var words = same ? null : WordTranslation.Between(capsule, world.Multiverse?.Rules.Words);
        foreach (var (resource, quantity) in pack)
        {
            if (!world.InventionOn || (!same && words is null))
            {
                lost.Add(new LeftBehind(LeftBehind.Resource, resource, words?.NameOfResource(resource), quantity));
                continue;
            }
            if ((same ? resource : TravelerBody.ResourceHere(words!, world, resource, quantity, lost)) is not { } here) continue;
            world.Invention!.Carry(body.Id.Value, here, (int)quantity);
            world.RecordResourceProduced(new ResourceType(here), quantity);
        }
    }
}
