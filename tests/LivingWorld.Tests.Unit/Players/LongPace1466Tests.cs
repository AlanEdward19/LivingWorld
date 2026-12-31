using LivingWorld.Api.Simulation;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1466: os ritmos longos da régua (dia, semana, mês e ano por segundo, e o máximo): dado do mundo, os mesmos ticks do pulo, para quem olha sem
/// jogador e para o admin.</summary>
public class LongPace1466Tests
{
    private static (SimulationHost Simulation, PlayerService Players) HostOf(Arm arm) => (new SimulationHost(new WorldHost(arm.World, arm.Clock)), new PlayerService(arm.Sink));

    [Fact]
    public void Every_world_offers_a_day_a_week_a_month_a_year_and_the_most_the_machine_can_do()
    {
        var world = Village(1466, initialPopulation: 20).World;
        var calendar = world.Calendar;

        Assert.Equal(
            [new LongPace(-2, "1 dia/s", calendar.HoursPerDay), new(-3, "1 semana/s", calendar.HoursPerDay * calendar.DaysPerWeek),
                new(-4, "1 mês/s", calendar.HoursPerMonth), new(-5, "1 ano/s", calendar.HoursPerYear), new(-6, "Máximo", null)],
            world.Players.Time.LongPacesOn(calendar));
        Assert.DoesNotContain("LongPaces", WorldSnapshot.Serialize(world), StringComparison.Ordinal); // quem não declara a sua não grava nada novo
    }

    [Fact]
    public void A_world_declares_its_own_paces()
    {
        var calendar = ScenarioRunner.DefaultCalendar;
        var read = LongPace.Read(["3 month", "max"], calendar);

        Assert.Equal([new LongPace(-2, "3 meses/s", 3.0 * calendar.HoursPerMonth), new(-3, "Máximo", null)], read.Value);
        Assert.Empty(LongPace.Read([], calendar).Value!);
    }

    [Theory]
    [InlineData("century")]
    [InlineData("0 day")]
    [InlineData("-1 day")]
    [InlineData("2 max")]
    [InlineData("1 2 day")]
    public void A_pace_nobody_can_read_is_refused_with_the_name_of_the_field(string pace)
    {
        var root = SandboxFixtures.Parse();
        root["Players"] = System.Text.Json.Nodes.JsonNode.Parse($"{{\"Time\":{{\"LongPaces\":[\"{pace}\"]}}}}");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains("Players.Time.LongPaces", loaded.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_observer_gets_the_ticks_of_the_skip_only_more_of_them_a_second()
    {
        var arm = Village(1467, initialPopulation: 20);
        var (simulation, players) = HostOf(arm);
        simulation.SetObserverSpeed(SimulationHost.SkipRung);
        var skip = simulation.Plan(arm.World, players);
        Assert.False(skip.Long);

        foreach (var pace in arm.World.Players.Time.LongPacesOn(arm.World.Calendar))
        {
            simulation.SetObserverSpeed(pace.Rung);
            var plan = simulation.Plan(arm.World, players);

            Assert.Equal((skip.Mode, skip.DeltaMs, true), (plan.Mode, plan.DeltaMs, plan.Long));
            Assert.Equal(pace.HoursPerSecond ?? double.PositiveInfinity, plan.TicksPerSecond * plan.DeltaMs / WorldMillis.HourTick);
            Assert.Equal(pace.Rung, simulation.Rung(arm.World, players));
        }
        simulation.ResetRhythmOverrides();
        Assert.False(simulation.Plan(arm.World, players).Long);
    }

    [Fact]
    public void With_someone_playing_only_the_admin_runs_the_world_that_fast()
    {
        var arm = Village(1468, initialPopulation: 20);
        var (simulation, players) = HostOf(arm);
        simulation.SetObserverSpeed(-5);
        Assert.True(players.Incarnate(arm.World, Pick(arm.World).Id, "ana").IsSuccess);
        Assert.False(simulation.Plan(arm.World, players).Long); // o relógio é de quem joga

        simulation.SetAccelerated(true, -5);
        Assert.True(simulation.Plan(arm.World, players).Long);
        Assert.Equal(-5, simulation.Rung(arm.World, players));

        simulation.SetAccelerated(true); // sem degrau, o pulo de sempre
        Assert.False(simulation.Plan(arm.World, players).Long);
        Assert.Equal(SimulationHost.SkipRung, simulation.Rung(arm.World, players));
    }

    [Fact]
    public void The_meter_tells_the_speed_of_the_last_seconds_and_starts_over_after_a_stop()
    {
        var meter = new SpeedMeter();
        Assert.Equal(0, meter.HoursPerSecond);
        long hour = 0;
        for (int ms = 0; ms <= 5000; ms += 10) meter.Note(ms, hour++ * WorldMillis.PerHour);
        Assert.Equal(100, meter.HoursPerSecond, 3); // uma hora a cada 10 ms

        for (int ms = 5010; ms <= 9000; ms += 10) if (ms % 100 == 0) meter.Note(ms, hour++ * WorldMillis.PerHour);
        Assert.Equal(10, meter.HoursPerSecond, 1); // a máquina ficou dez vezes mais lenta: a conta acompanha

        meter.Reset();
        Assert.Equal(0, meter.HoursPerSecond);
        meter.Note(20_000, 0); // outro mundo, mais novo
        meter.Note(20_100, 24 * WorldMillis.PerHour);
        Assert.Equal(240, meter.HoursPerSecond, 3);
    }

    [Fact]
    public void A_jump_tells_the_newest_things_that_happened_since_the_last_one_without_the_noise()
    {
        var sink = new BufferingWorldEventSink();
        var noise = Enum.GetValues<WorldEventKind>().First(EventLogCompactor.IsNoise);
        var kind = Enum.GetValues<WorldEventKind>().First(k => !EventLogCompactor.IsNoise(k));
        for (int tick = 1; tick <= 10; tick++)
        {
            sink.Record(new WorldEvent(tick, kind, $"{tick}"));
            sink.Record(new WorldEvent(tick, noise, "ruído"));
        }

        Assert.Equal(["8", "9", "10"], sink.EventsAfter(7, 40).Select(e => e.Payload));
        Assert.Equal(["9", "10"], sink.EventsAfter(0, 2).Select(e => e.Payload));
    }
}
