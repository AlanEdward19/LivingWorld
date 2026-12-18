using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#535 (AD-391): a régua do tempo é uma só. "1×" é tempo real (1 s de jogo por s) para o observador, o jogador da Vila e o do Sandbox; as
/// mesmas velocidades valem nos três (dado do motor) e o degrau seguinte, o pulo, corre as mesmas horas por segundo para todos. Sem escolha do
/// observador o mundo segue no ritmo ocioso dele (ADR-0050).</summary>
public class TimeRulerTests
{
    private sealed record Host(Arm Arm, SimulationHost Simulation, PlayerService Players);

    private static Host HostOf(Arm arm) => new(arm, new SimulationHost(new WorldHost(arm.World, arm.Clock)), new PlayerService(arm.Sink));

    private static RhythmPlan Cycle(Host host)
    {
        host.Simulation.Cycle(host.Players);
        return host.Simulation.LastPlan;
    }

    [Fact]
    public void Every_world_without_its_own_list_has_the_same_ruler_as_the_sandbox()
    {
        var sandbox = LivingWorld.Tests.Unit.Cities.SandboxFixtures.CoupleOnly(LivingWorld.Tests.Unit.Cities.SandboxFixtures.Parse());
        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(sandbox.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);

        Assert.Equal(loaded.Value.World.Players.Time.SpeedList, Village(5350).World.Players.Time.SpeedList);
        Assert.Equal([1, 3, 10, 60, 300], TimeRules.Default.SpeedList);
    }

    [Fact]
    public void One_times_is_the_same_world_rate_for_the_observer_and_for_the_player()
    {
        foreach (int speed in TimeRules.Default.SpeedList)
        {
            var observer = HostOf(Village(5351, initialPopulation: 20));
            observer.Simulation.SetObserverSpeed(speed);
            var watched = Cycle(observer);

            var player = HostOf(Village(5351, initialPopulation: 20));
            Assert.True(player.Players.Incarnate(player.Arm.World, Pick(player.Arm.World).Id, "ana").IsSuccess);
            Assert.True(player.Players.SetSpeed(player.Arm.World, player.Simulation, "ana", speed).IsSuccess);
            var played = Cycle(player);

            Assert.Equal((RhythmMode.RealTime, played.DeltaMs, played.TicksPerSecond), (watched.Mode, watched.DeltaMs, watched.TicksPerSecond));
            Assert.Equal(1000.0 * speed, watched.DeltaMs * watched.TicksPerSecond, 3); // N× = N segundos de jogo por segundo real
            Assert.Equal(speed, observer.Simulation.Rung(observer.Arm.World, observer.Players));
            Assert.Equal(speed, player.Simulation.Rung(player.Arm.World, player.Players));
        }
    }

    [Fact]
    public void The_skip_rung_runs_the_same_hours_per_second_for_the_observer_and_the_player()
    {
        var observer = HostOf(Village(5352, initialPopulation: 20));
        observer.Simulation.SetObserverSpeed(SimulationHost.SkipRung);
        var watched = Cycle(observer);

        var player = HostOf(Village(5352, initialPopulation: 20));
        Assert.True(player.Players.Incarnate(player.Arm.World, Pick(player.Arm.World).Id, "ana").IsSuccess);
        Assert.True(player.Players.Accelerate(player.Arm.World, "ana").IsSuccess);
        var played = Cycle(player);

        double HoursPerSecond(RhythmPlan plan) => plan.DeltaMs * plan.TicksPerSecond / WorldMillis.HourTick;
        Assert.Equal(RhythmMode.Accelerated, watched.Mode);
        Assert.Equal(HoursPerSecond(played), HoursPerSecond(watched), 6);
        Assert.Equal(observer.Simulation.SkipHoursPerSecond(observer.Arm.World), HoursPerSecond(watched), 6);
        Assert.Equal(SimulationHost.SkipRung, observer.Simulation.Rung(observer.Arm.World, observer.Players));
        Assert.Equal(SimulationHost.SkipRung, player.Simulation.Rung(player.Arm.World, player.Players));
        // Aceite: uma noite inteira (das 22 h às 6 h, 8 h de mundo) em no máximo 15 s reais com "pular"
        Assert.True(8.0 / HoursPerSecond(played) <= 15.0, $"{8.0 / HoursPerSecond(played)} s por noite");
    }

    [Fact]
    public void Without_a_choice_the_observer_keeps_the_idle_rhythm_and_a_new_world_forgets_the_choice()
    {
        var host = HostOf(Village(5353, initialPopulation: 20));
        var idle = Cycle(host);
        Assert.Equal((RhythmMode.Fast, WorldMillis.HourTick), (idle.Mode, idle.DeltaMs)); // ADR-0050: sem ninguém, o ritmo rápido do mundo
        Assert.Equal(SimulationHost.SkipRung, host.Simulation.Rung(host.Arm.World, host.Players)); // horas por segundo: o degrau do pulo, não "1×"

        host.Simulation.SetObserverSpeed(10);
        Assert.Equal(RhythmMode.RealTime, Cycle(host).Mode);
        host.Simulation.ResetRhythmOverrides();
        Assert.Null(host.Simulation.ObserverSpeed);
        Assert.Equal(RhythmMode.Fast, Cycle(host).Mode);
    }

    [Fact]
    public void A_player_entering_takes_the_clock_and_leaving_gives_it_back_to_the_observer()
    {
        var host = HostOf(Village(5354, initialPopulation: 20));
        var world = host.Arm.World;
        host.Simulation.SetObserverSpeed(300);
        Assert.True(host.Players.Incarnate(world, Pick(world).Id, "ana").IsSuccess);
        var played = Cycle(host);
        Assert.Equal((RhythmMode.RealTime, 50), (played.Mode, played.DeltaMs)); // o jogador entra em 1×, não no 300× de quem olhava
        Assert.Equal(1, host.Simulation.Rung(world, host.Players));

        Assert.True(host.Players.Logout(world, "ana").IsSuccess);
        Assert.Equal(2000, Cycle(host).DeltaMs); // e o observador volta ao degrau que escolheu
        Assert.Equal(300, host.Simulation.Rung(world, host.Players));
    }

    [Fact]
    public void Choosing_a_rung_turns_off_the_admin_acceleration()
    {
        var host = HostOf(Village(5355, initialPopulation: 20));
        host.Simulation.SetAccelerated(true);
        Assert.Equal(RhythmMode.Accelerated, Cycle(host).Mode);
        host.Simulation.SetObserverSpeed(1);
        Assert.False(host.Simulation.Accelerated);
        Assert.Equal((RhythmMode.RealTime, 50), (Cycle(host).Mode, host.Simulation.LastPlan.DeltaMs));
    }
}
