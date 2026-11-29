using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Round9Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#274 (épico #246): o 9º teste de jogo. Corpo livre sob aceleração de admin (1 h por tick), luz que acende sozinha, dinheiro do dia 1, humor com causa, dica de exaustão do dado
/// e as direções para ampliar a casa.</summary>
public class Playtest11Tests
{
    private static double Need(WorldState world, Npc npc, string id) => HomeLife.Value(world, npc, id, Now(world))!.Value;

    // --- 1. o corpo livre sob 1 h por tick ---

    [Fact]
    public void The_free_will_body_and_the_partner_take_care_of_themselves_through_four_days_of_admin_hour_ticks()
    {
        var (world, clock, service, marina, rafael) = Playing(startHour: 15);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int tv = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "tv");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, tv, "watch").IsSuccess); // o uso longo em curso do playtest

        double worstSleep = 100, worstHygiene = 100;
        int worstHealth = 100;
        for (int step = 0; step < 4 * 24; step++)
        {
            Assert.True(service.Advance(world, clock, "alan", 1, WorldMillis.HourTick).IsSuccess);
            foreach (var npc in new[] { marina, rafael })
            {
                worstSleep = Math.Min(worstSleep, npc.SleepAt(world.CurrentDate.TotalHours));
                worstHygiene = Math.Min(worstHygiene, Need(world, npc, "hygiene"));
                worstHealth = Math.Min(worstHealth, npc.Health);
            }
        }

        Assert.True(worstSleep > 3, $"o sono chegou a {worstSleep:F0}");
        Assert.True(worstHygiene > 3, $"a higiene chegou a {worstHygiene:F0}");
        Assert.True(worstHealth >= 90, $"a saúde chegou a {worstHealth}");
    }

    [Fact]
    public void The_hour_step_with_a_body_is_split_by_the_scenario_data_and_the_hour_stays_one_hour()
    {
        var (world, clock, service, _, _) = Playing();
        var time = world.Players.Time;
        var (step, per) = time.CapStep(WorldMillis.HourTick);
        Assert.True(step <= time.AcceleratedStepMs && per * step == WorldMillis.HourTick && per > 1);
        long start = world.CurrentDate.TotalMilliseconds;
        Assert.True(service.Advance(world, clock, "alan", 3, WorldMillis.HourTick).IsSuccess);
        Assert.Equal(3 * WorldMillis.PerHour, world.CurrentDate.TotalMilliseconds - start);
    }
}
