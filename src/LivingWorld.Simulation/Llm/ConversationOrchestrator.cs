using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Llm;

/// <summary>Pipeline completo de um turno de conversa:
/// <see cref="ConversationSessionStore"/> (registra o turno) -> <see cref="LlmContextAssembler"/>
/// (crença) -> <see cref="ILlmProvider"/> -> <see cref="LlmResponseValidator"/> -> válido aplica
/// <see cref="ConversationEffectsApplier"/>, inválido usa <see cref="FallbackResponder"/>. Provider
/// indisponível, erro ou orçamento por interação excedido (<paramref name="budgetPerInteraction"/>
/// do construtor, via cancelamento do <see cref="CancellationTokenSource"/>) sempre caem no mesmo
/// fallback — o tick nunca trava esperando a LLM (rules/llm-boundary.md).</summary>
/// <remarks>#303: com <paramref name="fallbackProvider"/> (o provedor de regras), a falha da LLM não cala o NPC: a reserva responde
/// pelo mesmo funil (validação e efeitos) e o turno diz o motivo (<see cref="ValidatedLlmTurn.Fallback"/>). Com
/// <c>worldGate</c>, a leitura do estado e a aplicação dos efeitos correm sob a trava do laço do relógio, e a espera pela LLM fora
/// dela: o mundo nunca pára esperando a rede.</remarks>
public sealed class ConversationOrchestrator
{
    private readonly ConversationSessionStore _sessions;
    private readonly ConversationEffectsApplier _effects;
    private readonly ILlmProvider _provider;
    private readonly ILlmProvider? _fallbackProvider;
    private readonly IReadOnlyList<string> _knownEmotions;
    private readonly TimeSpan _budgetPerInteraction;
    private readonly TimeProvider _time;

    /// <param name="time">#342: o relógio que corta o orçamento por interação (o do sistema por padrão; o teste injeta um
    /// relógio manual e prova o corte sem depender da carga da máquina). Nunca toca o mundo: só a espera pela rede.</param>
    public ConversationOrchestrator(
        ConversationSessionStore sessions, ConversationEffectsApplier effects, ILlmProvider provider,
        IReadOnlyList<string> knownEmotions, TimeSpan budgetPerInteraction, ILlmProvider? fallbackProvider = null, TimeProvider? time = null)
    {
        _sessions = sessions;
        _effects = effects;
        _provider = provider;
        _knownEmotions = knownEmotions;
        _budgetPerInteraction = budgetPerInteraction;
        _fallbackProvider = fallbackProvider;
        _time = time ?? TimeProvider.System;
    }

    /// <param name="own">#1458: o provedor da conta de quem fala, só para este turno; nulo = o do servidor. A falha dele cai no do servidor.</param>
    /// <param name="ownBudget">O prazo dele; nulo = o do construtor.</param>
    public async Task<ValidatedLlmTurn> SendMessageAsync(
        WorldState world, Npc npc, ConversationSession session, string playerUtterance,
        IReadOnlyList<string> allowedIntents, IReadOnlyList<string> allowedActions, TickContext ctx, object? worldGate = null,
        ILlmProvider? own = null, TimeSpan? ownBudget = null, string? language = null)
    {
        LlmContext context;
        lock (worldGate ?? new object())
        {
            // #320: desmaiado não responde: o motor encerra antes de chamar qualquer provedor (nada de LLM falando por um corpo caído).
            if (LivingWorld.Simulation.Objects.Fainting.Down(npc))
            {
                _sessions.EndConversation(session.SessionId);
                return new ValidatedLlmTurn($"{npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("desacordado", "desacordada", npc.Sex)} e não responde.", "neutral", "none", [], [],
                    LlmFallbackReason.Unconscious, Ended: true);
            }

            var transcript = _sessions.TranscriptOf(session.SessionId);
            if (_sessions.SendPlayerMessage(session.SessionId, playerUtterance, ctx) != SendMessageResult.Ok)
                return FallbackResponder.Respond(npc);

            context = LlmContextAssembler.Assemble(world, npc, session, playerUtterance, allowedIntents, allowedActions,
                tick: ctx.CurrentTick, transcript: transcript);
            if (language is not null) context = context with { Language = language }; // #1373
        }

        var answered = own ?? _provider;
        var (turn, reason) = await AskAsync(answered, context, ownBudget ?? _budgetPerInteraction);
        if (turn is null && (own is null ? _fallbackProvider : _fallbackProvider ?? _provider) is { } reserve)
            (turn, _) = await AskAsync(answered = reserve, context, _budgetPerInteraction);
        if (turn is null)
            return FallbackResponder.Respond(npc) with { Fallback = reason };

        lock (worldGate ?? new object())
        {
            // #1373: a lembrança fica no mundo, e o mundo é em português: da fala em outro idioma guarda-se o que ela fez
            bool foreign = language is not null && answered.FollowsLanguage;
            _effects.Apply(world, npc, ctx.CurrentTick, foreign ? turn with { Dialogue = SpeechLanguage.Memory(turn.Intent) } : turn);
            _sessions.RecordReply(session.SessionId, turn.Dialogue);
            bool ends = turn.ProposedActions.Contains(ConversationVocabulary.EndConversation);
            if (ends) _sessions.EndConversation(session.SessionId);
            return turn with { Fallback = reason, Ended = ends };
        }
    }

    /// <summary>Uma tentativa num provedor: o turno validado, ou nulo com o motivo da falha (sem chave, orçamento, tempo, erro,
    /// resposta fora do contrato). Nunca lança.</summary>
    private async Task<(ValidatedLlmTurn? Turn, LlmFallbackReason Reason)> AskAsync(ILlmProvider provider, LlmContext context, TimeSpan budget)
    {
        LlmResponse response;
        using (var cts = new CancellationTokenSource(budget, _time))
        {
            try
            {
                response = await provider.GetResponseAsync(context, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Orçamento por interação excedido: a chamada externa foi interrompida, nunca esperada até o fim.
                return (null, LlmFallbackReason.Timeout);
            }
            catch (LlmUnavailableException unavailable)
            {
                return (null, unavailable.Reason);
            }
            catch (Exception)
            {
                // Provider indisponível/erro — degrada, nunca trava o tick.
                return (null, LlmFallbackReason.Error);
            }
        }

        var validation = LlmResponseValidator.Validate(response, context, _knownEmotions);
        return validation.IsValid ? (validation.Turn!, LlmFallbackReason.None) : (null, LlmFallbackReason.Invalid);
    }
}
