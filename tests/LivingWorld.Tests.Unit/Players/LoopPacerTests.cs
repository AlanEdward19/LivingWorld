using LivingWorld.Api.Simulation;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#248: o laço do relógio anda por prazo: o tempo do ciclo não atrasa o mundo.</summary>
public class LoopPacerTests
{
    /// <summary>Roda o laço simulado por <paramref name="seconds"/> com ciclos de <paramref name="cycleMs"/> e devolve quantos ticks couberam.</summary>
    private static int Ticks(double seconds, double cycleMs, double tps, Func<double, double>? extra = null)
    {
        var pacer = new LoopPacer();
        double now = 0;
        int ticks = 0;
        while (now < seconds * 1000)
        {
            now += cycleMs + (extra?.Invoke(now) ?? 0);
            ticks++;
            double delay = pacer.DelayMs(now, tps);
            now += Math.Max(delay, 0);
        }
        return ticks;
    }

    [Fact]
    public void A_cycle_that_takes_time_does_not_slow_the_world()
    {
        Assert.InRange(Ticks(10, 0, 20), 199, 201);
        Assert.InRange(Ticks(10, 12, 20), 199, 201); // antes: 10 s / (50 + 12) ms = 161 ticks
        Assert.InRange(Ticks(10, 30, 20), 199, 201);
    }

    /// <summary>#1361: com fome, a escala do mundo muda um pouco a cada tique. O prazo recomeçava em todos, o ciclo e o atraso da espera (o Windows arredonda para 15 ms) não saíam dela, e o
    /// mundo andava até um terço mais devagar do que dizia: a tela de quem corre passava à frente do corpo.</summary>
    [Fact]
    public void A_pace_that_drifts_every_cycle_still_keeps_the_time_it_says()
    {
        var pacer = new LoopPacer();
        double now = 0, tps = 20, asked = 0;
        for (int i = 0; i < 400; i++)
        {
            now += 6; // o ciclo
            asked += 1000 / tps;
            double delay = pacer.DelayMs(now, tps);
            if (delay > 0) now += Math.Ceiling(delay / 15.6) * 15.6;
            tps *= 1.001;
        }
        Assert.InRange(now / asked, 0.98, 1.02);
    }

    /// <summary>De um ritmo lento a um muito mais rápido o atraso do lento não vira uma rajada.</summary>
    [Fact]
    public void A_very_different_pace_starts_over()
    {
        var pacer = new LoopPacer();
        pacer.DelayMs(0, 1);
        Assert.Equal(20, pacer.DelayMs(1200, 50), 3);
    }

    [Fact]
    public void A_cycle_longer_than_the_period_runs_back_to_back_and_a_long_stall_is_forgiven()
    {
        Assert.InRange(Ticks(10, 80, 20), 120, 126); // ciclo de 80 ms num período de 50: o que dá é 1/0,08 s, sem espera
        // uma travada de 2 s no meio não vira 40 ciclos de recuperação disparados: o prazo recomeça
        int stalled = Ticks(10, 5, 20, now => now is > 4000 and < 4010 ? 2000 : 0);
        Assert.InRange(stalled, 150, 175);
    }

    /// <summary>#1597: com o ciclo maior que o período o laço não parava, e quem esperava a trava do mundo (o retrato do lugar, o comando) ficava sem ela.</summary>
    [Fact]
    public void A_late_loop_still_leaves_the_world_free_for_who_waits_and_an_early_one_waits_as_before()
    {
        Assert.Equal(9.5, LoopPacer.RestMs(-200, 95), 3);
        Assert.Equal(9.5, LoopPacer.RestMs(2, 95), 3);
        Assert.Equal(40, LoopPacer.RestMs(40, 10), 3);
        Assert.InRange(LoopPacer.RestMs(0, 0.5), 0.01, 0.1); // o ritmo rápido, de ciclos curtos, perde no máximo um décimo
    }

    [Fact]
    public void A_new_pace_restarts_the_deadline_from_now()
    {
        var pacer = new LoopPacer();
        Assert.InRange(pacer.DelayMs(100, 20), 49, 50);
        Assert.InRange(pacer.DelayMs(1000, 1), 999, 1000); // o admin baixou a velocidade: 1 tick por segundo, de agora
    }
}
