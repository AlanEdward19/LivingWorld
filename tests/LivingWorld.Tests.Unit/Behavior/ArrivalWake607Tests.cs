using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#607: no passo fino, quem viaja com uma necessidade já urgente acorda na chegada, não uma hora depois da saída (ficava parado no fim da perna, "em viagem", até a hora seguinte).</summary>
public class ArrivalWake607Tests
{
    [Theory]
    [InlineData("sleep")]
    [InlineData("hunger")]
    [InlineData("thirst")]
    [InlineData("none")] // controle: sem urgência a chegada já era o despertar
    public void A_traveller_with_an_already_urgent_need_wakes_on_arrival(string urgent)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0).World;
        world.TickDeltaMs = 1000;
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(1001), "Ana Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, city.Location,
            motherId: null, fatherId: null, household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
            profession: ProfessionType.None, currentLocation: city.Location, city: city.Id);
        world.AddNpc(npc);
        long now = world.CurrentDate.TotalMilliseconds;
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours); // as quedas do mundo: sem elas nada fica urgente
        foreach (var need in new[] { "sleep", "hunger", "thirst" }) Assert.True(npc.SetBuiltinNeedAtMs(need, need == urgent ? 5 : 95, now));

        long arrival = now + 34_000; // a conversa a 34 s dali
        npc.SetCurrentActionAtMs(ActionType.Travel, now);
        npc.SetTravelPurpose(ActionType.Socialize);
        npc.SetTravelLeg(new CellCoord(city.Location.X + 1, city.Location.Y), arrival);

        Assert.Equal(arrival, NpcWakeScheduler.ComputeNextWakeMs(npc, world.NeedsRules, world.ActionCatalog, now, world, arrival));
    }
}
