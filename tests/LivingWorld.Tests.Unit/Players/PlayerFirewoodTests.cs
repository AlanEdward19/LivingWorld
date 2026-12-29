using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1338: o corpo do jogador cata, na mesma mata dos vizinhos, a lenha que aquece a casa; a madeira da obra continua sendo outra coisa.</summary>
public class PlayerFirewoodTests
{
    private static (Arm Arm, Npc Npc, PlayerService Service) Ready(ulong seed = 3)
    {
        var (arm, npc, service, _) = PlayerNatureTests.InTheWoods(seed);
        npc.SetHunger(90, arm.World.CurrentDate.TotalHours);
        return (arm, npc, service);
    }

    private static ResourceType Fuel(WorldState world) => new(world.HearthRules!.FuelResourceId);

    private static long InHands(Npc npc, WorldState w) => npc.CarriedResourceId == Fuel(w).Id ? npc.CarriedQuantity : 0;

    [Fact]
    public void The_wood_a_player_gathers_keeps_the_fire_of_the_house()
    {
        var (arm, npc, service) = Ready();
        var w = arm.World;
        var rules = w.HearthRules!;
        var home = w.FindHousehold(npc.Household!.Value)!;
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "woods");
        Assert.Equal(["gather_fuel"], offer.Verbs);
        Assert.Equal(rules.FuelResourceId, offer.Resources.Single().ResourceId);
        long standing = w.Hearth!.City(npc.City.Value)!.StandingMilli, now = w.CurrentDate.TotalMilliseconds;
        int hunger = npc.HungerAt(w.CurrentDate.TotalHours);

        var done = service.Interact(w, "alan", "woods", offer.Id, "gather_fuel");
        Assert.True(done.IsSuccess, done.Error);
        Assert.Equal(rules.GatherUnitsPerDay, done.Value!.Quantity); // o dia de mata de um vizinho
        Assert.Equal(w.StreetRules.CrewHoursPerDay * (long)WorldMillis.PerHour, npc.StepReadyAtMs - now);
        Assert.Equal("gather_fuel", PlayerTasks.Of(w, npc)!.Action);
        while (PlayerTasks.Of(w, npc) is not null) arm.Clock.Tick(w, 600_000);
        Assert.Equal(rules.GatherUnitsPerDay, InHands(npc, w));
        Assert.True(w.Hearth.City(npc.City.Value)!.StandingMilli <= standing - rules.GatherUnitsPerDay * 1000, "saiu da mata comum");
        Assert.True(npc.HungerAt(w.CurrentDate.TotalHours) <= hunger - rules.GatherHunger, "e deu fome");

        // guardada em casa, é a lenha do fogo: a mesma casa, sem ela, fica fria
        foreach (bool stored in (bool[])[true, false])
        {
            var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
            var house = copy.FindHousehold(home.Id)!;
            foreach (var each in copy.Npcs) each.TryDebitWallet(each.Wallet);
            foreach (var shop in copy.Workplaces) if (shop.Stock.GetValueOrDefault(Fuel(copy)) is > 0 and var had) shop.Withdraw(Fuel(copy), had);
            copy.UseHearth(copy.HearthRules! with { GatherUnitsPerDay = 0 }, copy.Hearth); // ninguém mais da casa vai à mata
            foreach (var each in copy.Hearth!.Houses) each.EmberMilli = 0;
            if (house.Stock.GetValueOrDefault(Fuel(copy)) is > 0 and var mine) house.Withdraw(Fuel(copy), mine);
            if (stored) house.Deposit(Fuel(copy), InHands(npc, w));
            new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s.Name is "climate-year" or "weather" or HearthSystem.SystemName).ToList()).Run(copy, 24);
            var fire = copy.Hearth.Houses.Single(h => h.Household == home.Id.Value);
            Assert.True(fire.NeedMilli > 0, "é inverno");
            Assert.Equal(stored, fire.BurnedMilli > 0);
        }
    }

    [Fact]
    public void Stopping_early_keeps_what_was_already_gathered()
    {
        var (arm, npc, service) = Ready();
        var w = arm.World;
        w.UseHearth(w.HearthRules! with { GatherUnitsPerDay = 4 }, w.Hearth);
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "woods");
        long standing = w.Hearth!.City(npc.City.Value)!.StandingMilli;
        Assert.True(service.Interact(w, "alan", "woods", offer.Id, "gather_fuel").IsSuccess);
        long whole = npc.StepReadyAtMs - w.CurrentDate.TotalMilliseconds;
        for (long gone = 0; gone < whole / 2; gone += 600_000) arm.Clock.Tick(w, 600_000);
        Assert.True(service.Interrupt(w, "alan").IsSuccess);
        Assert.Equal(2, InHands(npc, w));
        Assert.Equal(standing - 2000, w.Hearth.City(npc.City.Value)!.StandingMilli);
    }

    [Theory]
    [InlineData("mata vazia")]
    [InlineData("fome")]
    [InlineData("neve")]
    [InlineData("sem a regra")]
    public void The_same_things_that_stop_a_neighbour_stop_the_player(string why)
    {
        var (arm, npc, _) = Ready();
        var w = arm.World;
        Assert.Contains(PlayerService.Reach(w, "alan")!, o => o.Kind == "woods");
        switch (why)
        {
            case "mata vazia": w.Hearth!.City(npc.City.Value)!.StandingMilli = 0; break;
            case "fome": npc.SetHunger(w.HearthRules!.GatherHunger, w.CurrentDate.TotalHours); break;
            case "neve": foreach (var r in w.Weather!.Regions) r.SnowMm = w.ClimateRules.Weather!.CartStopSnowCm; break;
            default: w.UseHearth(null); break;
        }

        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "woods");
        Assert.Contains(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature"); // a árvore da obra segue ali
    }
}
