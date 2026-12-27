using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#690: a linha e a mãe têm as mesmas pessoas (o mesmo id) nas mesmas horas, e a mesma thread pode viver as duas: a memória do tick
/// não passa de um mundo para o outro.</summary>
public class TwoWorldsOneThreadTests
{
    private static (WorldState World, Npc Npc, MarketIndex Index) Departing(int dx)
    {
        var world = ScenarioRunner.Create(1, inventionRules: ScenarioRunner.DefaultInventionRules).World;
        var npc = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(npc.Household!.Value)!.Location;
        long now = world.CurrentDate.TotalHours;
        npc.MoveTo(home, now);
        npc.SetIntent(ActionType.Socialize, now, $"{home.X + dx},{home.Y}");
        npc.SetCurrentAction(ActionType.Travel, now);
        npc.SetTravelPurpose(ActionType.Socialize);
        return (world, npc, MarketIndex.BuildForTick(world));
    }

    [Fact]
    public void A_departure_in_one_world_does_not_say_where_the_same_person_goes_in_the_other()
    {
        var (mother, there, index) = Departing(3);
        var (line, here, lineIndex) = Departing(-4);
        Assert.Equal(there.Id, here.Id);
        long now = mother.CurrentDate.TotalHours;
        var target = new CellCoord(here.CurrentLocation.X - 4, here.CurrentLocation.Y);

        BehaviorDecisionSystem.PackOnDeparture(mother, there, index, now);
        Assert.Equal(new CellCoord(there.CurrentLocation.X + 3, there.CurrentLocation.Y), BehaviorDecisionSystem.TravelArrival(mother, there, index)!.Value.To);
        Assert.Equal(target, BehaviorDecisionSystem.TravelArrival(line, here, lineIndex)!.Value.To);
        Assert.Equal(target, BehaviorDecisionSystem.TravelLegNow(line, here, lineIndex)!.Value.To);
    }
}
