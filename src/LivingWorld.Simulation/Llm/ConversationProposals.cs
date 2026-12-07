using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Llm;

/// <summary>#303: o que o motor deixa a LLM propor neste turno, lido do estado do NPC (nunca da fala): toda intenção do
/// vocabulário fechado, menos convidar quem não tem casa; e, de ação, só encerrar a conversa. Fora desta lista a resposta inteira
/// é rejeitada pelo <see cref="LlmResponseValidator"/>.</summary>
public static class ConversationProposals
{
    public static IReadOnlyList<string> IntentsFor(WorldState world, Npc npc)
    {
        bool hasHome = npc.Household is { } h && world.FindHousehold(h) is not null;
        return hasHome ? ConversationVocabulary.Intents : ConversationVocabulary.Intents.Where(i => i != "invite").ToList();
    }

    public static IReadOnlyList<string> ActionsFor(WorldState world, Npc npc) => ConversationVocabulary.Actions;
}
