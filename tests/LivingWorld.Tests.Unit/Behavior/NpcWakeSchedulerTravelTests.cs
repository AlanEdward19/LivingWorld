using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#152: quem viaja com chegada conhecida não acorda de hora em hora só porque a duração máxima de Travel
/// venceu ou porque a próxima ação da rotina, para onde já vai, pede saída antecipada.</summary>
public class NpcWakeSchedulerTravelTests
{
    private const long Now = 10;

    /// <summary>Mundo sem decaimento e sem faixas de rotina: os únicos candidatos são o fim da ação e a chegada.</summary>
    private static (WorldState World, Npc Npc) LongTrip()
    {
        var catalog = ActionCatalog.Create(
            Enum.GetValues<ActionType>().ToDictionary(a => a, _ => 4), routineSlots: [], defaultAction: ActionType.Idle).Value!;
        var needs = NeedsRules.Create(
            hungerDecayPerHour: 0, thirstDecayPerHour: 0, sleepDecayPerHour: 0, socialDecayPerHour: 0,
            urgencyThreshold: 70, maxActionSelectionSteps: 10, hysteresisEnabled: false,
            continuityBonus: 0, homelessSleepEfficiency: 0.5).Value!;
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, 1, ScenarioRunner.DefaultMap(1),
            ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            needs, catalog, ScenarioRunner.DefaultLifeStageRules);
        world.CurrentDate = WorldDate.Epoch(ScenarioRunner.DefaultCalendar).AddHours(Now);
        var npc = new Npc(
            new NpcId(1), "n", Sex.Male, WorldDate.Epoch(ScenarioRunner.DefaultCalendar).AddYears(-20),
            ScenarioRunner.DefaultCulture, new CellCoord(0, 0), null, null, null, 100,
            Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            ProfessionType.None, new CellCoord(0, 0),
            currentAction: ActionType.Travel, actionStartedAtTick: 0); // a duração máxima (4 h) venceu no tick 4
        return (world, npc);
    }

    [Fact]
    public void Traveler_past_the_max_travel_duration_sleeps_until_the_known_arrival()
    {
        var (world, npc) = LongTrip();

        long wake = NpcWakeScheduler.ComputeNextWakeTick(
            npc, world.NeedsRules, world.ActionCatalog, Now, world, travelArrivalTick: Now + 6);

        Assert.Equal(Now + 6, wake);
    }

    [Fact]
    public void Traveler_whose_arrival_tick_already_passed_is_still_reevaluated_next_hour()
    {
        var (world, npc) = LongTrip();

        long wake = NpcWakeScheduler.ComputeNextWakeTick(
            npc, world.NeedsRules, world.ActionCatalog, Now, world, travelArrivalTick: Now);

        Assert.Equal(Now + 1, wake);
    }

    [Fact]
    public void Traveler_without_a_known_arrival_still_wakes_when_the_action_duration_is_over()
    {
        var (world, npc) = LongTrip();

        long wake = NpcWakeScheduler.ComputeNextWakeTick(npc, world.NeedsRules, world.ActionCatalog, Now, world);

        Assert.Equal(Now + 1, wake);
    }

    [Fact]
    public void Traveler_already_heading_to_the_next_routine_action_waits_for_the_boundary_instead_of_leaving_early_again()
    {
        // #282: a rotina é a da pessoa (acordar, preparo, turno do lugar); com 3 h de preparo há horas acordadas antes do turno.
        var catalog = ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.DefaultLivingRhythm with { PrepHours = 3 } };
        // #353: no mapa de região (célula de ~250 m) a ida ao posto ocupa horas; na vila de 1,5 m chega no mesmo tick e não antecipa
        var (world, clock) = ScenarioRunner.Create(42, actionCatalog: catalog, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 48); // dois dias: a contratação diária já empregou gente
        long dayStart = world.CurrentDate.TotalHours - world.CurrentDate.Hour + 24;
        var away = world.Households.Select(h => h.Location).Concat(world.Workplaces.Select(w => w.Location)).Distinct().ToList();
        const LivingWorld.Domain.Population.Body.LifeStage adult = LivingWorld.Domain.Population.Body.LifeStage.Adult;
        long now = 0;
        int untilWork = 0;
        var (npc, _) = (
            from candidate in world.Npcs
            where candidate.IsAlive && candidate.Employer is not null
                && world.LifeStageRules.LifeStageOf(candidate.AgeYears(world.CurrentDate)) == adult
            from cell in away
            where cell != candidate.CurrentLocation
            select (candidate, cell)).First(pair =>
        {
            Rested(pair.candidate, dayStart);
            pair.candidate.MoveTo(pair.cell, dayStart);
            if (BehaviorDecisionSystem.CommuteLeadHours(world, pair.candidate, ActionType.Work) < 1) return false;
            for (long h = dayStart; h < dayStart + 24; h++)
            {
                if (CareerRoutine.At(world, pair.candidate, catalog, pair.candidate.Profession, adult, h) == ActionType.Work) continue;
                int until = CareerRoutine.HoursUntilChange(world, pair.candidate, catalog, pair.candidate.Profession, adult, h);
                if (until < 2 || CareerRoutine.At(world, pair.candidate, catalog, pair.candidate.Profession, adult, h + until) != ActionType.Work)
                    continue;
                (now, untilWork) = (h, until);
                return true;
            }
            return false;
        });
        world.CurrentDate = WorldDate.Epoch(world.CurrentDate.Calendar).AddHours(now);
        Rested(npc, now);
        long lead = BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work);
        Assert.Equal(untilWork, CareerRoutine.HoursUntilChange(world, npc, catalog, npc.Profession, adult, now));
        Assert.True(untilWork >= 2, $"a rotina muda em {untilWork} h: o teste não distinguiria os dois casos");

        long Wake(ActionType? purpose)
        {
            npc.SetTravelPurpose(purpose);
            return NpcWakeScheduler.ComputeNextWakeTick(
                npc, world.NeedsRules, world.ActionCatalog, now, world, travelArrivalTick: now + 50);
        }

        Assert.Equal((now + Math.Max(1, untilWork - lead), now + untilWork), (Wake(null), Wake(ActionType.Work)));
    }

    /// <summary>Necessidades cheias e a caminho: o despertar só depende da rotina e do trajeto.</summary>
    private static void Rested(Npc npc, long now)
    {
        npc.SetHunger(100, now);
        npc.SetThirst(100, now);
        npc.SetSleep(100, now);
        npc.SetSocial(100, now);
        npc.SetCurrentAction(ActionType.Travel, now);
    }
}
