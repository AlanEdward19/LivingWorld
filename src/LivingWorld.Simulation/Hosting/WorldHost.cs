using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hosting;

/// <summary>Wrapper mutável de mundo canônico (feature "criar mundo"): antes desta classe,
/// `Program.cs` registrava `WorldState`/`WorldClock` como singletons fixos e nada no processo
/// conseguia trocar de mundo em runtime. `Replace` é o único ponto que troca a instância —
/// endpoints e closures devem sempre ler `Current`/`Clock` no momento do uso, nunca guardar a
/// referência antiga.</summary>
public sealed class WorldHost(WorldState initialWorld, WorldClock initialClock)
{
    public WorldState Current { get; private set; } = initialWorld;
    public WorldClock Clock { get; private set; } = initialClock;

    /// <summary>Quem atende a virada do dia do mundo aberto, qualquer que ele seja (<see cref="WorldClock.DayTurned"/>).</summary>
    public void OnDayTurned(Action<WorldState> attend) => Clock.DayTurned = _dayTurned = attend;

    /// <summary>O mesmo para cada hora cheia fora dela (<see cref="WorldClock.HourTurned"/>).</summary>
    public void OnHourTurned(Action<WorldState> attend) => Clock.HourTurned = _hourTurned = attend;

    private Action<WorldState>? _dayTurned, _hourTurned;

    /// <summary>Avisado depois de o mundo aberto ser trocado por outro.</summary>
    public Action? Replaced { get; set; }

    public void Replace(WorldState world, WorldClock clock)
    {
        Current = world;
        Clock = clock;
        (Clock.DayTurned, Clock.HourTurned) = (_dayTurned, _hourTurned);
        Replaced?.Invoke();
    }
}
