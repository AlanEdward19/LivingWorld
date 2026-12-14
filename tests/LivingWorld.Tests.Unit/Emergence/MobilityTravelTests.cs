using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Emergence;

/// <summary>#61 fatia A: a tecnologia de mobilidade adotada encurta todo deslocamento do NPC, não só a despensa.</summary>
public class MobilityTravelTests
{
    private static readonly EmergenceRules Rules = EmergenceRules.Mobility;

    private static void ForceAdoption(WorldState world)
    {
        var cities = world.ActiveCities().Select(c => c.Id).ToList();
        world.AddTechnology(new Technology(
            world.Npcs.First().Culture, EmergenceRules.MobilityCategory, new TechnologyVector([7, 0, 0]), 0, cities[0], null, cities));
    }

    [Fact]
    public void Travel_ticks_shrink_with_the_adopted_pace_never_below_one_and_zero_when_already_there()
    {
        var (world, _) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        var npc = world.Npcs.First();
        // #353: as horas exatas arredondadas uma vez; a ~6,5 h o ritmo adotado (7 pontos) tira horas cheias, a ~2 h só minutos
        var far = new CellCoord(npc.CurrentLocation.X + 28, npc.CurrentLocation.Y + 28);
        long baseTicks = Mobility.TravelTicks(world, npc, npc.CurrentLocation, far, 1.0);
        long adjacent = Mobility.TravelTicks(world, npc, npc.CurrentLocation, new CellCoord(npc.CurrentLocation.X + 1, npc.CurrentLocation.Y), 1.0);

        ForceAdoption(world);

        Assert.True(baseTicks > 1);
        Assert.True(Mobility.TravelTicks(world, npc, npc.CurrentLocation, far, 1.0) < baseTicks);
        Assert.Equal(Math.Max(1, adjacent), Math.Max(1, Mobility.TravelTicks(world, npc, npc.CurrentLocation, new CellCoord(npc.CurrentLocation.X + 1, npc.CurrentLocation.Y), 1.0)));
        Assert.True(Mobility.TravelTicks(world, npc, npc.CurrentLocation, new CellCoord(npc.CurrentLocation.X + 1, npc.CurrentLocation.Y), 1.0) >= 1);
        Assert.Equal(0, Mobility.TravelTicks(world, npc, npc.CurrentLocation, npc.CurrentLocation, 1.0));
    }

    private static double TravelShare(ulong seed, bool adopted)
    {
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        if (adopted) ForceAdoption(world);
        long travel = 0, total = 0;
        for (int i = 0; i < world.Calendar.HoursPerDay * 30; i++)
        {
            clock.Run(world, 1);
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive) continue;
                total++;
                if (npc.CurrentAction == ActionType.Travel) travel++;
            }
        }
        return (double)travel / Math.Max(1, total);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Adopted_mobility_lowers_the_share_of_npc_hours_spent_travelling_in_most_seeds()
    {
        int lower = 0;
        for (ulong seed = 1; seed <= 20; seed++)
            if (TravelShare(seed, true) < TravelShare(seed, false)) lower++;

        Assert.True(lower >= 18, $"só {lower}/20 seeds reduziram a fração em Travel");
    }

    private static string Trace(WorldState world) =>
        string.Join(";", world.Npcs.OrderBy(n => n.Id.Value).Select(n => $"{n.Id.Value}:{n.CurrentLocation.X},{n.CurrentLocation.Y}:{n.CurrentAction}"));

    [Trait("Speed", "Slow")]
    [Fact]
    public void Zeroing_the_pace_bonus_changes_where_npcs_are_after_ten_years_with_the_same_technology_in_state()
    {
        var (on, clockOn) = ScenarioRunner.Create(5, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        var (off, clockOff) = ScenarioRunner.Create(5, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules with { PaceBonusPctPerPoint = 0 });
        ForceAdoption(on);
        ForceAdoption(off);
        // Dois mundos independentes: lado a lado em vez de um depois do outro.
        Parallel.Invoke(() => clockOn.Run(on, on.Calendar.HoursPerYear * 10), () => clockOff.Run(off, off.Calendar.HoursPerYear * 10));

        Assert.NotEqual(Trace(on), Trace(off));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(on), WorldSnapshot.CanonicalHash(off));
    }

    /// <summary>AD-167: o bônus fica guardado por cidade, mas uma tecnologia nova (ou adotada) o refaz na hora.</summary>
    [Fact]
    public void Pace_bonus_memo_follows_a_new_adoption()
    {
        var (world, _) = ScenarioRunner.Create(5, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        var city = world.ActiveCities().First().Id;
        world.AddTechnology(new Technology(
            world.Npcs.First().Culture, EmergenceRules.MobilityCategory, new TechnologyVector([1, 0, 0]), 0, city, null, [city]));
        int before = Mobility.BonusPct(world, city);

        ForceAdoption(world);

        Assert.Equal((Rules.PaceBonusPctPerPoint, 7 * Rules.PaceBonusPctPerPoint), (before, Mobility.BonusPct(world, city)));
    }

    private static (WorldState World, Npc Npc) CommuterFarFromWork()
    {
        var (world, clock) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        clock.Run(world, world.Calendar.HoursPerDay * 30);
        var npc = world.Npcs.First(n => n.IsAlive && n.Employer is not null);
        // #469: longe do posto por uma distância fixa (antes: 14 células de onde a pessoa estivesse ao fim do mês, que dependia de ela
        // estar em casa ou já no posto naquela hora; do posto, 14 células davam 2 h antes e depois do passo adotado)
        var work = world.Workplaces.First(w => w.Id == npc.Employer).Location;
        npc.MoveTo(new CellCoord(work.X + 28, work.Y + 28), 0);
        return (world, npc);
    }

    [Fact]
    public void Commute_lead_time_and_scheduled_arrival_shrink_with_adopted_pace()
    {
        var (world, npc) = CommuterFarFromWork();
        Assert.True(BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work) >= 2, $"lead={BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work)} loc={npc.CurrentLocation}");
        long leadBefore = BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work);
        npc.SetCurrentAction(ActionType.Travel, 0);
        npc.SetTravelPurpose(ActionType.Work);
        var index = MarketIndex.BuildForTick(world);
        long arrivalBefore = BehaviorDecisionSystem.TravelArrivalTick(world, npc, index)!.Value;

        ForceAdoption(world);

        Assert.True(BehaviorDecisionSystem.CommuteLeadHours(world, npc, ActionType.Work) < leadBefore);
        Assert.True(BehaviorDecisionSystem.TravelArrivalTick(world, npc, index)!.Value < arrivalBefore);
    }

    [Fact]
    public void Household_relocation_trip_to_another_city_arrives_sooner_with_adopted_pace()
    {
        var (world, _) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Rules);
        var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
        var household = world.FindHousehold(npc.Household!.Value)!;
        var far = new LivingWorld.Domain.Cities.City(
            world.NextCityId(), new CellCoord(npc.CurrentLocation.X + 28, npc.CurrentLocation.Y + 28), 0, null, // #353: ida de horas exatas
            LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(far);
        household.BeginRelocation(far.Id);
        npc.SetCurrentAction(ActionType.Travel, 0);
        var index = MarketIndex.BuildForTick(world);
        long before = BehaviorDecisionSystem.TravelArrivalTick(world, npc, index)!.Value;

        ForceAdoption(world);

        long after = BehaviorDecisionSystem.TravelArrivalTick(world, npc, index)!.Value;
        Assert.True(before > 2, $"arrival={before}");
        Assert.True(after < before);
    }
}
