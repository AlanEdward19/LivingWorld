namespace LivingWorld.Domain.Llm;

/// <summary>Contexto somente-leitura montado a partir do conhecimento do NPC — nunca do
/// estado global (rules/llm-boundary.md). O provider não tem como escrever no mundo.
/// <paramref name="NpcKnowledgeSummary"/>, <paramref name="PlayerUtterance"/> e <paramref
/// name="AllowedIntents"/> são o contrato original; os demais são opcionais —
/// todo campo novo tem default seguro, então nenhum código existente que constrói
/// <see cref="LlmContext"/> só com os 3 primeiros campos precisa mudar.</summary>
/// <param name="BeliefFacts">Relatos de crença do NPC — nunca a versão de Verdade
/// quando as duas divergem. Quem monta o contexto (fora do escopo desta task) é
/// responsável por só chamar a consulta de Crença.</param>
/// <param name="RelevantMemories">Memórias recuperadas por relevância (Recall) já filtradas pelo
/// conhecimento do NPC — mesmo formato de <see cref="MemoryCandidate"/> usado na saída,
/// reaproveitado aqui como entrada.</param>
/// <param name="AllowedActions">Ações que este NPC pode legitimamente executar neste contexto —
/// o <c>proposedActions</c> da resposta é validado contra esta lista (fora do escopo desta task;
/// só o transporte é adicionado aqui).</param>
/// <param name="SessionId">Metadados da <c>ConversationSession</c> —
/// <c>long?</c> em vez de referenciar o tipo de <c>LivingWorld.Simulation</c> diretamente:
/// <c>LivingWorld.AI</c> não tem (e não deve ganhar) referência a Simulation, só ao snapshot
/// somente-leitura que chega por aqui.</param>
public sealed record LlmContext(
    string NpcKnowledgeSummary,
    string PlayerUtterance,
    IReadOnlyList<string> AllowedIntents,
    IReadOnlyList<string>? BeliefFacts = null,
    IReadOnlyList<MemoryCandidate>? RelevantMemories = null,
    IReadOnlyList<string>? AllowedActions = null,
    long? SessionId = null,
    long? SessionOpenedAtTick = null,
    NpcDialogueState? State = null,
    IReadOnlyList<DialogueLine>? Transcript = null,
    string? Language = null); // #1373: o idioma da fala (SpeechLanguage); nulo = português

/// <summary>#303: uma fala já dita nesta conversa (só o texto de tela da sessão, nunca fato do mundo), para a LLM manter o fio.</summary>
/// <param name="FromSpeaker">Verdadeiro para a fala de quem conversa com o NPC; falso para a resposta do NPC.</param>
public sealed record DialogueLine(bool FromSpeaker, string Text);

/// <summary>#237: o que o motor já sabe do NPC e da relação dele com quem fala, lido do estado (nunca inventado pelo
/// provider): é com isto que o provider "sem LLM" monta a fala. Opcional — quem não o preenche mantém o contrato antigo.</summary>
/// <param name="UrgentNeed">Necessidade mais urgente (<c>hunger</c>, <c>thirst</c>, <c>sleep</c> ou <c>social</c>); null se nenhuma aperta.</param>
/// <param name="Affection">Afeto do NPC por quem fala (0 a 100; 0 = desconhecidos); null se ainda não se conhecem.</param>
/// <param name="Relation">#260: o laço de quem fala com o NPC, lido da família do estado (<c>spouse</c>, <c>betrothed</c>, <c>parent</c>, <c>child</c>); null para quem não é da família.</param>
/// <param name="HourOfDay">#260: a hora do dia do mundo agora (0 a <paramref name="HoursPerDay"/> menos um): a saudação não diz "Bom dia" à meia-noite.</param>
/// <param name="Activity">#303: o que o NPC está fazendo agora (o <c>ActionType</c> corrente do motor); null se nada.</param>
/// <param name="Mood">#303: a emoção dominante do NPC pelo catálogo de humor do cenário (nome de tela); null sem catálogo.</param>
/// <param name="Illness">#303: como o NPC se sente da doença em curso, só o que ele sente (<c>sick</c> ou <c>bedridden</c>), nunca o nome da doença.</param>
/// <param name="Symptoms">#320/#303: o que o corpo sente agora, já em palavras por intensidade (ex.: "náusea forte", "acabou de desmaiar"),
/// nunca o número cru; null se nada.</param>
/// <param name="Betrothal">#1186: o que a pessoa diz da espera pelo casamento (a cobrança, a mágoa, o ultimato, por que desistiu); null se nada.</param>
/// <param name="HasHome">#303: se o NPC tem casa; <paramref name="AtHome"/> se está nela agora.</param>
public sealed record NpcDialogueState(
    int Health,
    string? UrgentNeed,
    double? Affection,
    double? Trust,
    int Agreeableness,
    int Extroversion,
    int Altruism,
    string? Relation = null,
    int? HourOfDay = null,
    int HoursPerDay = 24,
    string? Activity = null,
    string? Mood = null,
    string? Illness = null,
    bool? HasHome = null,
    bool? AtHome = null,
    IReadOnlyList<string>? Symptoms = null,
    string? Betrothal = null);

public sealed record MemoryCandidate(string Event, int Importance);

/// <summary>DTO tipado e validável — nunca aplicado direto ao mundo.</summary>
public sealed record LlmResponse(
    string Dialogue,
    string Emotion,
    string Intent,
    IReadOnlyList<string> ProposedActions,
    IReadOnlyList<MemoryCandidate> MemoryCandidates,
    [property: System.Text.Json.Serialization.JsonIgnore] LlmUsage? Usage = null);

/// <summary>#303: custo e latência de uma chamada (medido pelo provedor; nunca lido do JSON da LLM, por isso fora da serialização do DTO) a uma LLM de verdade (medida, nunca entra no mundo).</summary>
public sealed record LlmUsage(
    string Provider, string Model, long LatencyMs, long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens)
{
    public long TotalTokens => InputTokens + OutputTokens + CacheReadTokens + CacheWriteTokens;
}

/// <summary>#303: por que a conversa caiu no provedor de reserva (regras). <see cref="None"/> = respondeu quem foi pedido;
/// <see cref="Unconscious"/> = o NPC desmaiou: o motor encerra sem chamar provedor nenhum (#320). #329: <see cref="NoCredential"/> = nenhuma
/// conta ligada nem chave no servidor; <see cref="AuthExpired"/> = a API recusou a credencial (401): o dono roda <c>ant auth login</c> de novo.
/// #60 (a conta é do jogador): <see cref="RateLimited"/> = a conta bateu o limite de pedidos (429; espera o <c>retry-after</c>);
/// <see cref="NoCredit"/> = a conta está sem crédito ou cota (402, teto de gasto, organização suspensa); <see cref="Offline"/> = sem
/// conexão com a API (rede caída ou bloqueada); <see cref="Overloaded"/> = a API está sobrecarregada (529/503).</summary>
public enum LlmFallbackReason { None, NoCredential, Budget, Timeout, Error, Invalid, Unconscious, AuthExpired, RateLimited, NoCredit, Offline, Overloaded }

/// <summary>#303/#60: o motivo da reserva em código curto, o mesmo na API, no log e no cliente (nunca a mensagem da exceção).</summary>
public static class LlmFallbackCodes
{
    public static string Of(LlmFallbackReason reason) => reason switch
    {
        LlmFallbackReason.None => "none",
        LlmFallbackReason.NoCredential => "no-credential",
        LlmFallbackReason.AuthExpired => "auth-expired",
        LlmFallbackReason.Budget => "budget",
        LlmFallbackReason.Timeout => "timeout",
        LlmFallbackReason.Invalid => "invalid",
        LlmFallbackReason.Unconscious => "unconscious",
        LlmFallbackReason.RateLimited => "rate-limited",
        LlmFallbackReason.NoCredit => "no-credit",
        LlmFallbackReason.Offline => "offline",
        LlmFallbackReason.Overloaded => "overloaded",
        _ => "error",
    };
}

/// <summary>#303: o provedor não pode responder agora (sem chave, orçamento, erro, resposta fora do contrato). A mensagem nunca
/// carrega segredo nem o corpo da resposta remota: só o motivo. #60: <paramref name="retryAfter"/> = quanto falta para o provedor
/// voltar a tentar (o <c>retry-after</c> da API ou a espera do próprio provedor); nulo quando não há espera.</summary>
public sealed class LlmUnavailableException(LlmFallbackReason reason, string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public LlmFallbackReason Reason { get; } = reason;

    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>#303: o vocabulário fechado do que a LLM pode propor numa conversa. O motor escolhe, por estado, o subconjunto
/// permitido de cada turno (<see cref="LlmContext.AllowedIntents"/>/<see cref="LlmContext.AllowedActions"/>); fora dele, a
/// resposta inteira é rejeitada.</summary>
public static class ConversationVocabulary
{
    /// <summary>Intenções (rótulos da fala, sem efeito no mundo): responder, perguntar, cumprimentar, despedir, agradecer,
    /// recusar, avisar, consolar, prometer e convidar.</summary>
    public static readonly IReadOnlyList<string> Intents =
        ["greet", "answer", "ask", "farewell", "thank", "decline", "warn", "comfort", "promise", "invite"];

    /// <summary>Encerrar a conversa: o motor fecha a sessão (a única ação de mundo que a conversa propõe hoje).</summary>
    public const string EndConversation = "end_conversation";

    public static readonly IReadOnlyList<string> Actions = [EndConversation];
}

/// <summary>Fronteira única de saída da LLM. Toda chamada é opcional por design — quem
/// implementa nunca pode escrever no mundo, só propor.</summary>
public interface ILlmProvider
{
    Task<LlmResponse> GetResponseAsync(LlmContext context, CancellationToken cancellationToken = default);

    /// <summary>#1373: responde no idioma pedido (<see cref="LlmContext.Language"/>); falso = sempre em português, e o cliente traduz.</summary>
    bool FollowsLanguage => false;
}
