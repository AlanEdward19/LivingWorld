using LivingWorld.Domain.Llm;

namespace LivingWorld.AI;

/// <summary>#60: o que um turno de conversa gastou da conta Claude do jogador, para ele ver na tela. <paramref name="LatencyMs"/> e
/// <paramref name="Tokens"/> são deste turno (0 quando nada foi à API: reserva sem chamada); os <c>Conversation*</c>, a conversa toda;
/// <paramref name="SessionTokens"/>, tudo desde que o servidor ligou. <paramref name="RetryInSeconds"/>: quanto falta para o provedor
/// voltar a chamar a API (limite da conta, sem crédito, rede caída); 0 sem espera.</summary>
public sealed record LlmTurnUsage(
    long LatencyMs, long Tokens, int ConversationTurns, long ConversationTokens, long ConversationLatencyMs, long SessionTokens, int RetryInSeconds);

/// <summary>#60: o gasto da sessão inteira (desde que o servidor ligou): chamadas à API e quantas responderam, tokens de entrada, saída
/// e lidos do cache, latência p50/p95 das chamadas e por que os turnos caíram nas regras.</summary>
public sealed record LlmSessionUsage(
    int Calls, int Answered, long InputTokens, long OutputTokens, long CachedTokens, long LatencyP50Ms, long LatencyP95Ms,
    int Turns, int Fallbacks, int RateLimited, int NoCredit, int Offline, int Timeouts, int Rejected)
{
    public long Tokens => InputTokens + OutputTokens + CachedTokens;
}

/// <summary>#60: o medidor do gasto da conta Claude do jogador, só medida (nunca entra no mundo nem decide nada). O provedor grava cada
/// chamada à API (latência e tokens, inclusive a que falhou ou foi rejeitada depois); a rota de conversa fecha o turno com o motivo
/// da reserva. Seguro entre threads; as latências guardadas são as últimas <see cref="Window"/> chamadas.</summary>
public sealed class LlmUsageMeter
{
    public const int Window = 1_000;

    private sealed class Conversation
    {
        public int Turns;
        public long Tokens;
        public long LatencyMs;
        public long TurnLatencyMs;
        public long TurnTokens;
    }

    private readonly object _gate = new();
    private readonly Dictionary<long, Conversation> _conversations = new();
    private readonly Queue<long> _latencies = new();
    private int _calls, _answered, _turns, _fallbacks, _rateLimited, _noCredit, _offline, _timeouts, _rejected;
    private long _input, _output, _cached;

    /// <summary>Uma chamada que chegou à API (ou esperou por ela): a latência sempre; os tokens só se a API os cobrou.</summary>
    public void RecordCall(long? sessionId, long latencyMs, LlmUsage? usage)
    {
        lock (_gate)
        {
            _calls++;
            if (usage is not null) _answered++;
            _input += usage?.InputTokens ?? 0;
            _output += usage?.OutputTokens ?? 0;
            _cached += (usage?.CacheReadTokens ?? 0) + (usage?.CacheWriteTokens ?? 0);
            _latencies.Enqueue(latencyMs);
            if (_latencies.Count > Window) _latencies.Dequeue();
            if (sessionId is not { } id) return;
            var c = Of(id);
            c.TurnLatencyMs += latencyMs;
            c.TurnTokens += usage?.TotalTokens ?? 0;
        }
    }

    /// <summary>Fecha o turno da conversa <paramref name="sessionId"/> com quem respondeu e devolve o que ele gastou.</summary>
    public LlmTurnUsage EndTurn(long sessionId, LlmFallbackReason outcome, TimeSpan retryIn)
    {
        lock (_gate)
        {
            _turns++;
            Count(outcome);
            var c = Of(sessionId);
            c.Turns++;
            c.Tokens += c.TurnTokens;
            c.LatencyMs += c.TurnLatencyMs;
            var turn = new LlmTurnUsage(c.TurnLatencyMs, c.TurnTokens, c.Turns, c.Tokens, c.LatencyMs, _input + _output + _cached,
                (int)Math.Ceiling(Math.Max(0, retryIn.TotalSeconds)));
            c.TurnLatencyMs = 0;
            c.TurnTokens = 0;
            return turn;
        }
    }

    public LlmSessionUsage Session()
    {
        lock (_gate)
        {
            var sorted = _latencies.Order().ToArray();
            return new LlmSessionUsage(_calls, _answered, _input, _output, _cached, Percentile(sorted, 0.50), Percentile(sorted, 0.95),
                _turns, _fallbacks, _rateLimited, _noCredit, _offline, _timeouts, _rejected);
        }
    }

    private void Count(LlmFallbackReason outcome)
    {
        if (outcome == LlmFallbackReason.None) return;
        _fallbacks++;
        switch (outcome)
        {
            case LlmFallbackReason.RateLimited: _rateLimited++; break;
            case LlmFallbackReason.NoCredit: _noCredit++; break;
            case LlmFallbackReason.Offline: _offline++; break;
            case LlmFallbackReason.Timeout: _timeouts++; break;
            case LlmFallbackReason.Invalid: _rejected++; break;
        }
    }

    private Conversation Of(long id)
    {
        if (!_conversations.TryGetValue(id, out var c)) _conversations[id] = c = new Conversation();
        return c;
    }

    /// <summary>Nearest-rank: o menor valor com pelo menos <paramref name="p"/> das amostras até ele; 0 sem amostra.</summary>
    public static long Percentile(long[] sorted, double p) =>
        sorted.Length == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
}
