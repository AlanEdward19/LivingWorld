namespace LivingWorld.AI;

/// <summary>#303: orçamento de tokens da LLM paga, por conversa e por dia (UTC, relógio real do hospedeiro, nunca do motor).
/// Antes de chamar, <see cref="HasRoom"/>; depois, <see cref="Record"/> com o que a API cobrou. Estourou: o provedor recusa e a
/// conversa cai nas regras. Seguro entre threads (as rotas HTTP chamam em paralelo).</summary>
public sealed class LlmTokenBudget(long perSession, long perDay, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<long, long> _bySession = new();
    private readonly object _gate = new();
    private DateOnly _day;
    private long _today;

    public long PerSession => perSession;
    public long PerDay => perDay;

    public bool HasRoom(long? sessionId)
    {
        lock (_gate)
        {
            Roll();
            return _today < perDay && (sessionId is not { } id || _bySession.GetValueOrDefault(id) < perSession);
        }
    }

    public void Record(long? sessionId, long tokens)
    {
        lock (_gate)
        {
            Roll();
            _today += tokens;
            if (sessionId is { } id) _bySession[id] = _bySession.GetValueOrDefault(id) + tokens;
        }
    }

    public long UsedToday
    {
        get { lock (_gate) { Roll(); return _today; } }
    }

    private void Roll()
    {
        var day = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        if (day == _day) return;
        _day = day;
        _today = 0;
    }
}
