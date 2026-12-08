using LivingWorld.Simulation.Observation;

namespace LivingWorld.Api.Observation;

/// <summary>Heartbeat das fontes de observação: fonte que não manda <c>POST /observation/scope</c> dentro de
/// <see cref="Timeout"/> sai do registro. O tempo vem de um <see cref="TimeProvider"/> (o do sistema no host; um manual
/// no teste), e a purga periódica é um temporizador desse mesmo relógio. Toda mudança de escopo feita aqui passa pela
/// mesma trava, então a purga do temporizador não apaga o escopo que um POST acabou de gravar.</summary>
public sealed class ObservationHeartbeat(TimeProvider clock, TimeSpan timeout) : IDisposable
{
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _lastHeartbeatBySource = new(StringComparer.Ordinal);
    private ITimer? _purgeTimer;

    public TimeSpan Timeout { get; } = timeout;

    /// <summary>Duas purgas por janela de heartbeat (no mínimo 250 ms entre elas).</summary>
    public TimeSpan PurgePeriod => TimeSpan.FromMilliseconds(Math.Max(250, Timeout.TotalMilliseconds / 2));

    /// <summary>Fonte que sumiu (cliente fechado, rede caída) não pode ficar observando para sempre: a purga não espera o
    /// próximo POST de alguém, roda sozinha pelo relógio.</summary>
    public void StartPurging(Func<ObservationRegistry> registry)
    {
        lock (_lock)
        {
            _purgeTimer?.Dispose();
            _purgeTimer = clock.CreateTimer(_ => PurgeStale(registry()), null, PurgePeriod, PurgePeriod);
        }
    }

    /// <summary>Purga as fontes vencidas e grava (ou limpa, com <paramref name="scope"/> nulo) o escopo da fonte, renovando
    /// o heartbeat dela, tudo sob a trava.</summary>
    public void Apply(ObservationRegistry registry, string sourceId, SpaceScope? scope)
    {
        lock (_lock)
        {
            PurgeStaleLocked(registry);
            if (scope is { } value) registry.SetScope(sourceId, value);
            else registry.ClearScope(sourceId);
            _lastHeartbeatBySource[sourceId] = clock.GetUtcNow();
        }
    }

    public void PurgeStale(ObservationRegistry registry)
    {
        lock (_lock) PurgeStaleLocked(registry);
    }

    private void PurgeStaleLocked(ObservationRegistry registry)
    {
        var now = clock.GetUtcNow();
        var stale = _lastHeartbeatBySource.Where(pair => now - pair.Value > Timeout).Select(pair => pair.Key).ToList();
        foreach (var sourceId in stale)
        {
            _lastHeartbeatBySource.Remove(sourceId);
            registry.ClearScope(sourceId);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _purgeTimer?.Dispose();
            _purgeTimer = null;
        }
    }
}
