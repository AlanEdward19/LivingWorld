namespace LivingWorld.Api.Simulation;

/// <summary>#248: o prazo do laço do relógio. O período é 1/tps contado de prazo em prazo (relógio monotônico), e o tempo que o ciclo gasta sai
/// da espera: ciclo de 10 ms num período de 50 ms espera 40, não 50. Atrasado, a espera é zero até recuperar; atrasado mais que
/// <see cref="MaxLagMs"/> (ou <see cref="MaxLagPeriods"/> períodos) desiste do atraso em vez de correr atrás dele. Só um ritmo muito
/// diferente (<see cref="OtherPace"/>) recomeça o prazo de agora: a escala de quem corre com fome muda a cada tique, e o mundo nunca alcançava o que dizia andar (#1361).</summary>
public sealed class LoopPacer
{
    public const double MaxLagMs = 250;
    public const double MaxLagPeriods = 5;
    public const double OtherPace = 2;

    /// <summary>#1597: a parte do ciclo que o laço atrasado deixa o mundo solto. Sem ela, a trava voltava ao laço no instante em que ele a soltava, e quem a esperava
    /// (o retrato da cidade, o comando de quem joga) podia nunca a ter.</summary>
    public const double BreathShare = 0.1;

    /// <summary>A espera depois de um ciclo de <paramref name="cycleMs"/>: a do prazo, e nunca menos que o respiro.</summary>
    public static double RestMs(double delayMs, double cycleMs) => Math.Max(delayMs, cycleMs * BreathShare);

    private double _nextMs;
    private double _lastTps = -1;

    /// <summary>Quanto esperar (ms; zero ou menos: nada) depois de um ciclo que acabou em <paramref name="nowMs"/> com o ritmo <paramref name="tps"/>.</summary>
    public double DelayMs(double nowMs, double tps)
    {
        double period = 1000.0 / Math.Max(tps, 0.01);
        if (_lastTps <= 0 || tps > _lastTps * OtherPace || tps * OtherPace < _lastTps) _nextMs = nowMs;
        _lastTps = tps;
        _nextMs += period;
        if (nowMs - _nextMs > Math.Max(MaxLagMs, MaxLagPeriods * period)) _nextMs = nowMs;
        return _nextMs - nowMs;
    }
}
