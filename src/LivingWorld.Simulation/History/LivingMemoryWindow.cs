using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History;

/// <summary>Janela de memória viva: enquanto há testemunha, consulta resolve com fidelidade
/// alta e enviesada, sem converter para relato.</summary>
public static class LivingMemoryWindow
{
    private const double WitnessSignificanceBias = 0.05;

    public static bool HasLivingWitness(Fact fact, WorldState world)
    {
        foreach (var participant in fact.Participants)
        {
            if (world.FindNpc(participant) is { IsAlive: true })
                return true;
        }
        return false;
    }

    /// <summary>O que a testemunha viva (a de menor id entre as da história) lembra: enviesada para cima e, com a regra da testemunha
    /// imperfeita (#144), com erro de data, gravidade e às vezes de pessoa que cresce com o tempo. Nunca aplica operador de distorção.</summary>
    public static WitnessedAccount Recall(Fact fact, WorldState world)
    {
        var participants = fact.Participants;
        long tick = fact.Tick;
        double significance = fact.Significance;
        if (world.NeedsRules.Psyche is { Enabled: true } psyche && psyche.GossipOrDefault.WitnessError && WitnessOf(fact, world) is { } witness)
        {
            var known = new HeardFact(fact.Id.Value, fact.Kind, KnowledgeKind.None, participants[0].Value, Knowledge.Nobody, fact.Tick,
                (int)Math.Round(Math.Clamp(significance, 0, 1) * 100), 0, Knowledge.Nobody, fact.Tick);
            var said = Testimony.RecallOf(world, witness, known, world.CurrentDate.TotalHours);
            if (said != known)
            {
                tick = said.When;
                significance = said.Magnitude / 100.0;
                if (said.Who != known.Who) participants = [new NpcId(said.Who), .. participants.Skip(1)];
            }
        }
        return new WitnessedAccount(fact.Id, participants, fact.Kind, tick, fact.Location, Math.Min(1.0, significance + WitnessSignificanceBias), fact.Payload);
    }

    private static Npc? WitnessOf(Fact fact, WorldState world)
    {
        Npc? first = null;
        foreach (var id in fact.Participants)
            if (world.FindNpc(id) is { IsAlive: true } npc && (first is null || npc.Id.Value < first.Id.Value)) first = npc;
        return first;
    }
}
