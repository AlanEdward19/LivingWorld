using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Llm;

/// <summary>Resultado de <c>StartConversation(npcId)</c> — motivo determinístico
/// de recusa, nunca um bool solto de "aceitou/recusou".</summary>
public enum ConversationStartDecision
{
    Accepted,
    RejectedBusy,
    RejectedHostile,
    RejectedUnavailable,
}

/// <summary>Compatibilidade entre conversar e a <see cref="ActionType"/> corrente do NPC
/// — política oportunista: só <see cref="Forbidden"/> impede aceitar a
/// conversa; <see cref="RequiresPause"/> aceita e pausa a ação, <see cref="Compatible"/> aceita
/// e mantém a ação rodando.</summary>
public enum ConversationCompatibility
{
    Compatible,
    RequiresPause,
    Forbidden,
}

/// <summary>Parâmetros de disponibilidade social para conversa com LLM e
/// pesos/limiar de memória — cenário-driven, nenhum
/// literal em C#, mesmo padrão de <see cref="NeedsRules"/>. Os quatro últimos parâmetros têm
/// default para não quebrar chamadas existentes de <see cref="Create"/> anteriores a esta
/// task.</summary>
/// <remarks>Default usado quando o chamador (ex.: montagem de contexto de LLM em
/// <c>LivingWorld.Simulation</c>) não tem cenário próprio ainda: ver <see cref="Default"/>.</remarks>
/// <param name="HostileGrudge">#1295: a mágoa (0-100, já decaída) a partir da qual a pessoa recusa a conversa.</param>
/// <param name="OffenseHours">Por quantas horas de mundo uma ofensa do catálogo social ainda faz recusar.</param>
/// <param name="OffenseFrom">Quanto afeto e confiança, somados, a interação tira para contar como ofensa.</param>
/// <param name="RecallImportanceWeight">Peso da importância (0-100 normalizada) no score do
/// <c>Recall</c>.</param>
/// <param name="RecallRecencyWeight">Peso da recência (quão perto do tick atual) no score.</param>
/// <param name="RecallRelevanceWeight">Peso da sobreposição de termos com a consulta no
/// score.</param>
/// <param name="CanonicalMemoryImportanceThreshold">Memória com importância >= este limiar é
/// canônica (<see cref="CanonicalAttribute"/>); abaixo é volátil e compactável
/// livremente.</param>
public sealed record LlmRules(
    double HostileGrudge,
    IReadOnlyDictionary<ActionType, ConversationCompatibility> ActionCompatibility,
    double RecallImportanceWeight = 1.0,
    double RecallRecencyWeight = 1.0,
    double RecallRelevanceWeight = 1.0,
    int CanonicalMemoryImportanceThreshold = 50,
    double OffenseHours = 24,
    double OffenseFrom = 5)
{
    public static Result<LlmRules> Create(
        double hostileGrudge, IReadOnlyDictionary<ActionType, ConversationCompatibility> actionCompatibility,
        double recallImportanceWeight = 1.0, double recallRecencyWeight = 1.0, double recallRelevanceWeight = 1.0,
        int canonicalMemoryImportanceThreshold = 50, double offenseHours = 24, double offenseFrom = 5)
    {
        if (hostileGrudge is < 0 or > 100)
            return Result<LlmRules>.Fail("HostileGrudge: fora de [0,100]");

        foreach (var action in Enum.GetValues<ActionType>())
            if (!actionCompatibility.ContainsKey(action))
                return Result<LlmRules>.Fail($"ActionCompatibility: falta entrada declarada para {action}");

        if (recallImportanceWeight < 0)
            return Result<LlmRules>.Fail("RecallImportanceWeight: deve ser >= 0");
        if (recallRecencyWeight < 0)
            return Result<LlmRules>.Fail("RecallRecencyWeight: deve ser >= 0");
        if (recallRelevanceWeight < 0)
            return Result<LlmRules>.Fail("RecallRelevanceWeight: deve ser >= 0");
        if (canonicalMemoryImportanceThreshold is < 0 or > 100)
            return Result<LlmRules>.Fail("CanonicalMemoryImportanceThreshold: fora de [0,100]");
        if (!(offenseHours >= 0))
            return Result<LlmRules>.Fail("OffenseHours: deve ser >= 0");
        if (!(offenseFrom > 0))
            return Result<LlmRules>.Fail("OffenseFrom: deve ser > 0");

        return Result<LlmRules>.Ok(new LlmRules(
            hostileGrudge, actionCompatibility,
            recallImportanceWeight, recallRecencyWeight, recallRelevanceWeight, canonicalMemoryImportanceThreshold,
            offenseHours, offenseFrom));
    }

    /// <summary>Default usado quando o chamador não tem cenário próprio ainda — todo-Compatible,
    /// pesos iguais, limiar canônico no meio da escala.</summary>
    public static readonly LlmRules Default = Create(
        hostileGrudge: 20,
        actionCompatibility: Enum.GetValues<ActionType>().ToDictionary(a => a, _ => ConversationCompatibility.Compatible)).Value
        ?? throw new InvalidOperationException("LlmRules.Default inválida — bug no cenário");
}
