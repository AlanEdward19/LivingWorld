namespace LivingWorld.Tests.Shared;

/// <summary>#342 (compartilhado com os testes de integração): relógio que só anda quando o teste manda (<see cref="Advance"/>). Os temporizadores criados por ele (o
/// <see cref="CancellationTokenSource"/> com <see cref="TimeProvider"/>, o orçamento do orquestrador, o tempo do provedor) disparam
/// dentro do <see cref="Advance"/>, em ordem, na thread do teste: o corte por tempo vira um fato determinístico, sem relógio de
/// parede e sem depender da carga da máquina.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<Timer> _timers = [];
    private long _nowTicks;

    public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _nowTicks));

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Elapsed;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _nowTicks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Anda o relógio e dispara, um a um e na ordem do vencimento, os temporizadores que vencem até lá.</summary>
    public void Advance(TimeSpan by)
    {
        long target = Interlocked.Read(ref _nowTicks) + by.Ticks;
        while (true)
        {
            Timer? next;
            lock (_gate)
            {
                next = _timers.Where(t => t.DueTicks <= target).MinBy(t => t.DueTicks);
                if (next is null) break;
                Interlocked.Exchange(ref _nowTicks, Math.Max(_nowTicks, next.DueTicks));
                next.Rearm();
            }

            next.Fire(); // fora da trava: o callback pode criar ou desarmar outros temporizadores
        }

        Interlocked.Exchange(ref _nowTicks, target);
    }

    private sealed class Timer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
    {
        private long _periodTicks;

        public long DueTicks { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
                if (dueTime == Timeout.InfiniteTimeSpan) return true;
                DueTicks = Interlocked.Read(ref clock._nowTicks) + dueTime.Ticks;
                _periodTicks = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
                clock._timers.Add(this);
                return true;
            }
        }

        /// <summary>Sob a trava: tira da fila (uma vez) ou reagenda (periódico) antes de disparar.</summary>
        public void Rearm()
        {
            clock._timers.Remove(this);
            if (_periodTicks <= 0) return;
            DueTicks += _periodTicks;
            clock._timers.Add(this);
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (clock._gate) clock._timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
