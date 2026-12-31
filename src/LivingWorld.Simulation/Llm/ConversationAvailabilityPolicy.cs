using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;

namespace LivingWorld.Simulation.Llm;

/// <summary>Decide se um NPC aceita ou recusa `StartConversation` — modelo
/// oportunista: o NPC nunca é forçado a parar automaticamente; se aceitar, a ação
/// corrente segue rodando quando compatível, e só uma ação incompatível é candidata a pausa (a
/// pausa em si é responsabilidade do chamador — esta política só informa a compatibilidade).</summary>
public static class ConversationAvailabilityPolicy
{
    public readonly record struct Decision(ConversationStartDecision Result, ConversationCompatibility Compatibility, string? Why = null);

    /// <summary>As regras da conversa pedida pelo jogador (a rota <c>/conversations</c> e a interação do AD-197d): dormir é a única ação
    /// que não se interrompe para conversar; mágoa a partir de 20 é hostil.</summary>
    public static readonly LlmRules PlayerRules = LlmRules.Create(
        hostileGrudge: 20,
        actionCompatibility: Enum.GetValues<LivingWorld.Domain.Behavior.ActionType>().ToDictionary(
            a => a, a => a == LivingWorld.Domain.Behavior.ActionType.Sleep ? ConversationCompatibility.Forbidden : ConversationCompatibility.Compatible)).Value!;

    /// <summary>Fonte da ação atual é <see cref="BehaviorDecisionSystem"/> via <see
    /// cref="Npc.CurrentAction"/> — esta política nunca recalcula a decisão de comportamento,
    /// só lê o que já foi decidido. <paramref name="hostility"/>: o motivo de não querer conversa
    /// (<see cref="Hostility.Against"/>); nulo = nenhum. Confiança baixa sozinha não é hostilidade (#1295).</summary>
    public static Decision Evaluate(
        Npc npc, NeedsRules needsRules, LlmRules llmRules, string? hostility, long now)
    {
        // #320/#303: desmaiado não conversa (nem pelo jogador nem pela LLM): o motor recusa antes de abrir a sessão.
        if (LivingWorld.Simulation.Objects.Fainting.Down(npc))
            return new Decision(ConversationStartDecision.RejectedUnavailable, ConversationCompatibility.Forbidden);

        if (hostility is not null)
            return new Decision(ConversationStartDecision.RejectedHostile, ConversationCompatibility.Forbidden, hostility);

        var compatibility = npc.CurrentAction is { } action
            ? llmRules.ActionCompatibility[action]
            : ConversationCompatibility.Compatible;

        if (compatibility != ConversationCompatibility.Forbidden)
            return new Decision(ConversationStartDecision.Accepted, compatibility);

        var decision = npc.HasUrgentNeed(needsRules, now)
            ? ConversationStartDecision.RejectedBusy
            : ConversationStartDecision.RejectedUnavailable;
        return new Decision(decision, compatibility);
    }
}
