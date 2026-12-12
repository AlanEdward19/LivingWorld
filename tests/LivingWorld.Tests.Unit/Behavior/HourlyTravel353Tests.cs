using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#353: no passo de hora cheia a viagem custa o tempo real do caminho. A ida de segundos não ocupa a hora (chega e começa o
/// motivo no mesmo tick), o chão do dia alonga as horas fracionárias com um arredondamento só, as sobras somam (o tempo de caminho do
/// mundo é o real) e quem está numa ida de horas aparece no caminho, não na origem.</summary>
public class HourlyTravel353Tests
{
    private const long Hour = WorldMillis.PerHour;

    [Fact]
    public void A_seconds_walk_in_mud_is_rounded_once_and_takes_no_hour_of_the_hourly_step()
    {
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 5);
        clock.Run(world, 24);
        var npc = world.AliveNpcIndex.Alive[0];
        var from = world.ActiveCities().First().Location;
        var to = new CellCoord(Math.Max(0, from.X - 6), Math.Max(0, from.Y - 6));
        foreach (var r in world.Weather!.Regions) { r.SoilPm = 0; r.SnowMm = 0; r.MeanCenti = 1000; }
        long dryMs = Mobility.TravelMs(world, npc, from, to, 1.0);
        foreach (var r in world.Weather!.Regions) r.SoilPm = 950;
        long muddyMs = Mobility.TravelMs(world, npc, from, to, 1.0);

        // a lama alonga o caminho real; a hora de cima segue uma (era 1 h × fator → 2 h); o passo de hora cheia não gasta hora nenhuma
        Assert.True(muddyMs > dryMs && muddyMs < Hour / 60, $"seco {dryMs} ms, lama {muddyMs} ms");
        Assert.Equal((1L, 0L), (Mobility.TravelTicks(world, npc, from, to, 1.0), Mobility.HourlyTicks(world, npc, from, to, 1.0)));
    }

    [Fact]
    public void The_carried_remainder_makes_many_short_trips_cost_their_real_time()
    {
        var (world, _) = ScenarioRunner.Create(1, initialPopulation: 5);
        var npc = world.AliveNpcIndex.Alive[0];
        long walk = 40 * WorldMillis.PerSecond, paid = 0;
        int trips = 0, hourTrips = 0;
        for (; trips < 2000; trips++)
        {
            long ticks = Mobility.HourlyTicks(npc, walk);
            if (ticks > 0) hourTrips++;
            paid += ticks * Hour;
            Mobility.SettleHourlyTrip(npc, walk, ticks * Hour);
        }

        // 2000 idas de 40 s = 22,2 h de caminho: o passo cobra as mesmas horas (meia hora de folga), e quase toda ida chega no mesmo tick
        Assert.InRange(paid, trips * walk - Hour / 2, trips * walk + Hour / 2);
        Assert.Equal(22, hourTrips);
        Assert.Equal(0, Mobility.HourlyTicks(npc, 0));
    }

    /// <summary>A ida de segundos ao posto não come a hora antes do turno: quem começa o turno vem de casa no mesmo tick (antes: 2 h "em
    /// viagem" na lama, 1 h no seco, parado na célula de casa). Controle: a viagem sem motivo (a solidão crítica, #406) segue igual.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void A_seconds_commute_starts_the_shift_in_the_hour_it_leaves_home()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 2);
        clock.Run(world, 24 * 2);
        var last = new Dictionary<long, (CellCoord Loc, ActionType? Act)>();
        int starts = 0, sameHour = 0;
        long commutingHours = 0, personHours = 0;
        for (int hour = 0; hour < 24 * 3; hour++)
        {
            clock.Run(world, 1);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                personHours++;
                if (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work) commutingHours++;
                if (last.TryGetValue(npc.Id.Value, out var prev) && npc.CurrentAction == ActionType.Work && prev.Act != ActionType.Work
                    && prev.Loc != npc.CurrentLocation)
                {
                    starts++;
                    if (prev.Act != ActionType.Travel) sameHour++;
                }
                last[npc.Id.Value] = (npc.CurrentLocation, npc.CurrentAction);
            }
        }

        Assert.True(starts > 200, $"o teste precisa de turnos de verdade ({starts})");
        Assert.True(sameHour >= starts * 9 / 10, $"{sameHour}/{starts} turnos começaram na hora da saída de casa");
        Assert.True(commutingHours * 200 < personHours, $"{commutingHours} de {personHours} pessoas-hora a caminho do posto");
    }

    /// <summary>No mapa de região (célula de ~250 m) a ida leva horas: nas horas do meio a pessoa está numa célula do caminho, vista lá
    /// por quem olha a célula (<c>AliveNpcIndex.At</c>), e não na origem.</summary>
    [Fact]
    public void A_traveller_of_several_hours_is_on_the_way_in_the_hours_between()
    {
        var (world, clock) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights);
        int seen = 0;
        for (int hour = 0; hour < 24 * 4 && seen == 0; hour++)
        {
            clock.Run(world, 1);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to) continue;
                long now = world.CurrentDate.TotalMilliseconds;
                if (now <= npc.ActionStartedAtMs || now >= npc.TravelLegEndMs) continue;
                var pose = world.AliveNpcIndex.PoseOf(npc);
                Assert.NotNull(pose);
                Assert.NotEqual(npc.CurrentLocation, pose!.Value);
                Assert.Contains(npc, world.AliveNpcIndex.At(pose.Value));
                Assert.DoesNotContain(npc, world.AliveNpcIndex.At(npc.CurrentLocation));
                Assert.NotEqual(npc.CurrentLocation, to);
                seen++;
            }
        }

        Assert.True(seen > 0, "nenhuma ida de horas no mapa de região");
    }
}
