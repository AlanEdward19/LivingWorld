namespace LivingWorld.Api.Simulation;

/// <summary>#1466: como o laço corre num ritmo longo (seção <c>LongRun</c> da configuração do servidor). Nada aqui muda o mundo: só quanto tempo real cada
/// coisa leva.</summary>
public sealed record LongRunOptions
{
    /// <summary>Quanto o laço segura o mundo de uma vez (ms). Quem pede algo à API espera no máximo isto e o tick em curso.</summary>
    public double SliceMs { get; init; } = 40;

    /// <summary>A folga entre duas fatias (ms), em que os pedidos que esperavam entram.</summary>
    public double BreathMs { get; init; } = 1;

    /// <summary>Quantas vezes por segundo real quem olha recebe o mundo.</summary>
    public double UpdatesPerSecond { get; init; } = 4;

    /// <summary>Os acontecimentos contados em cada envio, os mais novos.</summary>
    public int EventsPerUpdate { get; init; } = 40;

    /// <summary>De quanto em quanto tempo real (s) o mundo é gravado, sempre numa virada do dia.</summary>
    public double SaveEverySeconds { get; init; } = 10;
}

/// <summary>#1466: a velocidade conseguida: horas de mundo por segundo real nos últimos segundos. Escrita pelo laço, lida por qualquer thread.</summary>
public sealed class SpeedMeter(double windowMs = 2000)
{
    private readonly Queue<(double At, long WorldMs)> _marks = new();
    private double _hoursPerSecond;

    public double HoursPerSecond => Volatile.Read(ref _hoursPerSecond);

    /// <summary>O mundo está em <paramref name="worldMs"/> no instante real <paramref name="nowMs"/>.</summary>
    public void Note(double nowMs, long worldMs)
    {
        if (_marks.Count > 0 && worldMs < _last) _marks.Clear(); // abriu outro mundo
        _last = worldMs;
        if (_marks.Count > 0 && nowMs - _newest < windowMs / 40) return;
        _newest = nowMs;
        _marks.Enqueue((nowMs, worldMs));
        while (_marks.Count > 2 && nowMs - _marks.Peek().At > windowMs) _marks.Dequeue();
        var (at, from) = _marks.Peek();
        if (nowMs > at) Volatile.Write(ref _hoursPerSecond, (worldMs - from) / 3600.0 / (nowMs - at));
    }

    /// <summary>O ritmo mudou ou o mundo parou: a média recomeça.</summary>
    public void Reset()
    {
        _marks.Clear();
        Volatile.Write(ref _hoursPerSecond, 0);
    }

    private long _last;
    private double _newest;
}
