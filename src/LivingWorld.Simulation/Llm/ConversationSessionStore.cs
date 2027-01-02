using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Llm;

public enum SendMessageResult { Ok, SessionNotFound, SessionInactive }

public enum EndConversationResult { Ok, SessionNotFound }

/// <summary>Ciclo start/send/end de uma <see cref="ConversationSession"/>. A expiração é preguiçosa e
/// não toca o mundo: cada sessão guarda o tick em que vence (só neste store, fora do snapshot) e é encerrada
/// no primeiro <see cref="SendPlayerMessage"/> ou <see cref="Tick"/> depois dele. Antes, agendar o evento
/// consumia um id canônico do mundo — abrir uma conversa mudava o hash. Implementa <see
/// cref="ISimulationSystem"/> só para o <see cref="Tick"/>, que varre apenas as sessões ativas.</summary>
[LivingCapability("CONVERSATION", Consumers = ["interaction.conversation"])]
public sealed class ConversationSessionStore : ISimulationSystem
{
    public const string SystemName = "llm-conversation-expiry";

    private readonly Dictionary<long, ConversationSession> _sessions = new();
    private readonly Dictionary<long, List<(long TurnId, string PlayerText)>> _turnsBySession = new();
    private readonly Dictionary<long, long> _expiresAtTick = new();
    private readonly Dictionary<long, List<DialogueLine>> _transcriptBySession = new();
    private readonly Dictionary<long, string> _ownerBySession = new();
    private long _nextSessionId;
    private long _nextTurnId;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (_expiresAtTick.Count == 0) return;
        foreach (var sessionId in _expiresAtTick.Where(e => e.Value <= ctx.CurrentTick).Select(e => e.Key).ToList())
            Expire(sessionId);
    }

    private void Expire(long sessionId)
    {
        _expiresAtTick.Remove(sessionId);
        if (_sessions.TryGetValue(sessionId, out var session) && session.IsActive)
            _sessions[sessionId] = session.Ended();
    }

    public ConversationSession? Find(long sessionId) => _sessions.GetValueOrDefault(sessionId);

    /// <summary>#1000: de que jogador é a conversa (nulo: de ninguém, e aí qualquer um a segue). Só neste store, fora do snapshot.</summary>
    public string? OwnerOf(long sessionId) => _ownerBySession.GetValueOrDefault(sessionId);

    public void Own(long sessionId, string playerId) => _ownerBySession[sessionId] = playerId;

    /// <summary>Turnos em ordem de <c>TurnId</c> monotônico — nunca ordem de chegada (Edge Case
    /// da spec: mensagens fora de ordem são serializadas por <c>TurnId</c>).</summary>
    public IReadOnlyList<(long TurnId, string PlayerText)> TurnsOf(long sessionId) =>
        _turnsBySession.TryGetValue(sessionId, out var turns) ? turns : [];

    /// <summary>Avalia disponibilidade social do NPC no tick atual (<see
    /// cref="ConversationAvailabilityPolicy"/>) e, só se aceito, abre a sessão e
    /// agenda a expiração <paramref name="expireAfterTicks"/> à frente.</summary>
    public (ConversationStartDecision Decision, ConversationSession? Session) StartConversation(
        Npc npc, NeedsRules needsRules, LlmRules llmRules, string? hostility,
        TickContext ctx, long expireAfterTicks)
    {
        var decision = ConversationAvailabilityPolicy.Evaluate(npc, needsRules, llmRules, hostility, ctx.CurrentTick);
        if (decision.Result != ConversationStartDecision.Accepted)
            return (decision.Result, null);

        long sessionId = _nextSessionId++;
        var session = new ConversationSession(sessionId, npc.Id, ctx.CurrentTick, ctx.CurrentTick, IsActive: true);
        _sessions[sessionId] = session;
        _turnsBySession[sessionId] = [];
        _expiresAtTick[sessionId] = ctx.CurrentTick + expireAfterTicks;

        return (ConversationStartDecision.Accepted, session);
    }

    /// <summary>AC2: registra o turno do jogador com <c>TurnId</c> monotônico. A ligação com o
    /// pipeline contexto→LLM→validação→resposta não é responsabilidade deste store (fora do
    /// escopo deste tipo — ver <c>ILlmProvider</c> e a validação de resposta).</summary>
    public SendMessageResult SendPlayerMessage(long sessionId, string text, TickContext ctx)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
            return SendMessageResult.SessionNotFound;
        if (_expiresAtTick.TryGetValue(sessionId, out var expiresAt) && expiresAt <= ctx.CurrentTick)
        {
            Expire(sessionId);
            return SendMessageResult.SessionInactive;
        }
        if (!session.IsActive)
            return SendMessageResult.SessionInactive;

        _turnsBySession[sessionId].Add((_nextTurnId++, text));
        Transcript(sessionId).Add(new DialogueLine(FromSpeaker: true, text));
        _sessions[sessionId] = session.WithTurn(ctx.CurrentTick);
        return SendMessageResult.Ok;
    }

    /// <summary>#303: a resposta do NPC já validada entra no fio da conversa (texto de tela, fora do snapshot e do hash).</summary>
    public void RecordReply(long sessionId, string text)
    {
        if (_sessions.ContainsKey(sessionId)) Transcript(sessionId).Add(new DialogueLine(FromSpeaker: false, text));
    }

    /// <summary>#303: as últimas <paramref name="max"/> falas da conversa, em ordem (o contexto da LLM não cresce sem fim).</summary>
    public IReadOnlyList<DialogueLine> TranscriptOf(long sessionId, int max = 12)
    {
        if (!_transcriptBySession.TryGetValue(sessionId, out var lines)) return [];
        return lines.Count <= max ? lines.ToList() : lines.GetRange(lines.Count - max, max);
    }

    private List<DialogueLine> Transcript(long sessionId)
    {
        if (!_transcriptBySession.TryGetValue(sessionId, out var lines)) _transcriptBySession[sessionId] = lines = [];
        return lines;
    }

    /// <summary>#690: o mundo aberto foi trocado por outro (outra linha, outro save): quem conversava não está nele. Os ids das pessoas se repetem
    /// entre as linhas, e sem isto responderia o outro eu, com as falas de cá.</summary>
    public void EndAll()
    {
        foreach (long id in _sessions.Where(s => s.Value.IsActive).Select(s => s.Key).ToArray()) EndConversation(id);
    }

    /// <summary>AC3: encerra a sessão sem apagar o histórico de turnos já registrado.</summary>
    public EndConversationResult EndConversation(long sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var session)) return EndConversationResult.SessionNotFound;
        _expiresAtTick.Remove(sessionId);
        _sessions[sessionId] = session.Ended();
        return EndConversationResult.Ok;
    }
}
