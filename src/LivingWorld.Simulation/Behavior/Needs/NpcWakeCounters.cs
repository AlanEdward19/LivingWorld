using LivingWorld.Domain.Behavior;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>O que determinou o próximo despertar de um NPC (o menor dos candidatos de
/// <see cref="NpcWakeScheduler.ComputeNextWakeTick"/>; no empate vale o primeiro desta ordem).</summary>
public enum WakeCause
{
    /// <summary>Uma necessidade vai cruzar o limiar de urgência num tick futuro.</summary>
    NeedCrossing,

    /// <summary>Uma necessidade já está além do limiar e a ação em curso não a atende: reavalia na hora seguinte.</summary>
    NeedAlreadyUrgent,
    ActionEnd,
    RoutineBoundary,
    TravelArrival,
    Attention,

    /// <summary>O candidato vencedor (fim de ação, fronteira, chegada) já passou: reavalia na hora seguinte.</summary>
    Overdue,

    /// <summary>Nenhum candidato: reavalia na hora seguinte.</summary>
    Fallback,
}

/// <summary>Contadores de trabalho do despertar por evento (#152): quantos NPCs acordaram, quantos acordaram sem trocar de
/// ação e o que agendou cada despertar. Só leitura para sensores e perfil; nenhuma decisão lê isto, não entra no hash
/// nem no snapshot.</summary>
public sealed class NpcWakeCounters
{
    private static readonly int Causes = Enum.GetValues<WakeCause>().Length;

    // Uma coluna por ação em curso, mais a última para "sem ação".
    private static readonly int Actions = Enum.GetValues<ActionType>().Max(a => (int)a) + 2;

    private readonly long[] _scheduledBy = new long[Causes];
    private readonly long[] _scheduledByAction = new long[Causes * Actions];
    private Dictionary<(WakeCause? Cause, ActionType? Before, ActionType? After, bool WithoutEffect), long>? _transitions;
    private Dictionary<long, WakeCause>? _pendingCause;

    /// <summary>Despertares processados por <c>BehaviorDecisionSystem</c>.</summary>
    public long Wakes { get; private set; }

    /// <summary>#353: dos despertares, os de quem saiu e chegou no mesmo tick (a ida de segundos), processados depois do lote do tick.</summary>
    public long SameHourArrivals { get; private set; }

    /// <summary>Despertares em que a ação em curso continuou a mesma, sem ser concluída nem reiniciada.</summary>
    public long WakesWithoutEffect { get; private set; }

    public long ScheduledBy(WakeCause cause) => _scheduledBy[(int)cause];

    /// <summary>Agendamentos por causa e pela ação que o NPC tinha em curso (<c>null</c> = nenhuma).</summary>
    public long ScheduledBy(WakeCause cause, ActionType? during) => _scheduledByAction[Index(cause, during)];

    private static int Index(WakeCause cause, ActionType? during) =>
        (int)cause * Actions + (during is { } action ? (int)action : Actions - 1);

    /// <summary>A tabela "ação antes → depois" (#152): despertares por causa, ação em curso ao acordar, ação que saiu da decisão e
    /// se foi sem efeito. Vazia até <see cref="TrackTransitions"/> (o perfil liga; o mundo que corre não paga por ela).</summary>
    public IReadOnlyDictionary<(WakeCause? Cause, ActionType? Before, ActionType? After, bool WithoutEffect), long> Transitions =>
        _transitions ?? [];

    public void TrackTransitions()
    {
        _transitions ??= [];
        _pendingCause ??= [];
    }

    internal void RecordWake(long npcId, ActionType? before, ActionType? after, bool withoutEffect)
    {
        Wakes++;
        if (withoutEffect) WakesWithoutEffect++;
        if (_transitions is null) return;
        WakeCause? cause = _pendingCause!.Remove(npcId, out var scheduled) ? scheduled : null; // nulo: ninguém calculou este despertar (chegou na mesma hora, nasceu, ou outra pessoa o adiantou)
        var key = (cause, before, after, withoutEffect);
        _transitions[key] = _transitions.GetValueOrDefault(key) + 1;
    }

    internal void RecordSameHourArrival() => SameHourArrivals++;

    internal void RecordScheduled(long npcId, WakeCause cause, ActionType? during)
    {
        if (_pendingCause is { } pending) lock (pending) pending[npcId] = cause; // RescheduleBatchParallel calcula em paralelo
        _scheduledBy[(int)cause]++;
        _scheduledByAction[Index(cause, during)]++;
    }

    /// <summary>O despertar marcado foi adiantado por outra pessoa: a causa guardada já não é a dele.</summary>
    internal void ForgetCause(long npcId) => _pendingCause?.Remove(npcId);

    public void Reset()
    {
        Wakes = 0;
        WakesWithoutEffect = 0;
        SameHourArrivals = 0;
        Array.Clear(_scheduledBy);
        Array.Clear(_scheduledByAction);
        _transitions?.Clear();
    }
}
