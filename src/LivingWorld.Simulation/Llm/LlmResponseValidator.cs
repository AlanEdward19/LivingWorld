using LivingWorld.Domain.Llm;

namespace LivingWorld.Simulation.Llm;

/// <summary>Motivo da rejeição total de uma <see cref="LlmResponse"/> —
/// nunca um bool solto, mesmo espírito de <c>ConversationStartDecision</c>.</summary>
public enum LlmValidationFailure
{
    None,
    MissingDialogue,
    UnknownEmotion,
    Truncated,
    ActionNotAllowed,
    IntentNotAllowed,
}

/// <summary>Turno já validado, pronto para <c>ConversationEffectsApplier</c> — mesmo molde
/// do <c>ValidatedLlmTurn</c> do design.md.</summary>
/// <remarks>#303: <paramref name="Fallback"/> diz por que quem respondeu foi a reserva (regras), <paramref name="Ended"/> se o motor
/// fechou a sessão pela proposta validada de encerrar, e <paramref name="Usage"/> o custo medido da chamada (só log).</remarks>
public sealed record ValidatedLlmTurn(
    string Dialogue,
    string Emotion,
    string Intent,
    IReadOnlyList<string> ProposedActions,
    IReadOnlyList<MemoryCandidate> MemoryCandidates,
    LlmFallbackReason Fallback = LlmFallbackReason.None,
    bool Ended = false,
    LlmUsage? Usage = null);

public sealed record LlmValidationResult(bool IsValid, LlmValidationFailure Failure, ValidatedLlmTurn? Turn);

/// <summary>Pipeline único de validação da saída da LLM (DTO sem dialogue, com emotion desconhecida
/// ou com JSON truncado -> rejeitado inteiro): schema (dialogue/emotion/coleções presentes) e
/// <c>proposedActions</c> subconjunto de <c>AllowedActions(npc, ctx)</c> (<see
/// cref="LlmContext.AllowedActions"/>). Qualquer falha em qualquer etapa rejeita a resposta
/// inteira — nunca autocorrige um campo isolado (rules/llm-boundary.md).</summary>
public static class LlmResponseValidator
{
    /// <summary>Liga/desliga o validador — só para o par de mutação exigido pela spec
    /// ("flag de teste desliga validador -> critério de segurança deve falhar").
    /// Nunca desligado em uso normal: todo caminho de produção deixa o valor default (ligado).</summary>
    public static bool EnforceValidation { get; set; } = true;

    public static LlmValidationResult Validate(LlmResponse response, LlmContext context, IReadOnlyList<string> knownEmotions)
    {
        if (!EnforceValidation)
            return new LlmValidationResult(true, LlmValidationFailure.None, ToTurn(response));

        if (string.IsNullOrEmpty(response.Dialogue))
            return Reject(LlmValidationFailure.MissingDialogue);

        if (response.Emotion is null || !knownEmotions.Contains(response.Emotion))
            return Reject(LlmValidationFailure.UnknownEmotion);

        if (response.ProposedActions is null || response.MemoryCandidates is null)
            return Reject(LlmValidationFailure.Truncated);

        var allowedActions = context.AllowedActions ?? [];
        if (response.ProposedActions.Any(action => !allowedActions.Contains(action)))
            return Reject(LlmValidationFailure.ActionNotAllowed);

        var allowedIntents = context.AllowedIntents ?? [];
        if (allowedIntents.Count > 0 && !allowedIntents.Contains(response.Intent))
            return Reject(LlmValidationFailure.IntentNotAllowed);

        return new LlmValidationResult(true, LlmValidationFailure.None, ToTurn(response));
    }

    private static LlmValidationResult Reject(LlmValidationFailure failure) =>
        new(false, failure, null);

    private static ValidatedLlmTurn ToTurn(LlmResponse response) =>
        new(response.Dialogue, response.Emotion, response.Intent, response.ProposedActions, response.MemoryCandidates, Usage: response.Usage);
}
