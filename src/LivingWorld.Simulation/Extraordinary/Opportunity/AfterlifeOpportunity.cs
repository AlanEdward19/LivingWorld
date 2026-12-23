using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Opportunity;

/// <summary>#217: o poder cujo alvo é um morto (trazer de volta, fazer partir, conversar com o fantasma) é uma oportunidade só, com o
/// morto que a pessoa mais quer, e nenhuma quando não há morto a alcançar.</summary>
internal static class AfterlifeOpportunity
{
    /// <summary>Há um morto que <paramref name="npc"/> quer alcançar agora? Pesa como uma necessidade urgente: sai da rotina e compara.</summary>
    internal static bool Presses(WorldState world, Npc npc, long tick)
    {
        if (world.Afterlife is null || world.CarrierOf(npc.Id) is null) return false;
        foreach (var opportunity in PowerOpportunityProvider.ApplicableTo(world, npc, tick))
            if (opportunity.Pull > 0) return true;
        return false;
    }

    /// <summary>Nulo = o poder não mira um morto (segue o caminho de sempre); senão a oportunidade, ou nenhuma.</summary>
    internal static (PowerOpportunity? Opportunity, bool Reaches)? For(
        WorldState world, Npc npc, PowerDescriptor power, IReadOnlyList<string> effects)
    {
        foreach (string token in effects)
        {
            (Npc Target, double Pull)? target;
            if (SoulMechanic.Restore.Accepts(token)) target = Resurrection.Longed(world, npc, effects);
            else if (SoulMechanic.ReleaseToken.Accepts(token)) target = Haunting.Near(world, npc);
            else if (MindMechanic.Commune.Accepts(token) && Haunting.Near(world, npc) is { } ghost) target = ghost;
            else continue;
            return target is { } found
                ? (PowerOpportunity.FromDescriptor(power, token, found.Target.Id) with { Pull = found.Pull }, true)
                : (null, true);
        }
        return null;
    }
}
