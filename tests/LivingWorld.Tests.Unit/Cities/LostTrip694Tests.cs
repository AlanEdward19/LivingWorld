using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694: quem saiu para comprar ou comer fora e deixou a casa no caminho (morreu, mudou-se) não deixa a ida aberta: a casa volta a comprar. Antes, quem ficava morria de fome com dinheiro e o mercado cheio.</summary>
public class LostTrip694Tests
{
    [Theory]
    [InlineData(null)]
    [InlineData("tired")]
    public void A_trip_whose_shopper_left_the_home_ends_and_the_home_shops_again(string? meal)
    {
        var run = Couple(body: false);
        Live(run, 1);
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var house = world.Food!.Of(home.Id.Value)!;
        Assert.Null(house.Trip);
        long now = world.CurrentDate.TotalMilliseconds;
        house.Trip = new GroceryTrip { Npc = run.Rafael.Id.Value, Store = 0, AtMs = now + 600_000, BackMs = now + 1_800_000, Meal = meal };
        world.FoodLedger().Out++;
        home.RemoveMember(run.Rafael.Id);
        run.Rafael.LeaveHousehold(world.CurrentDate);

        long runs = house.BigRuns + house.TopUps + house.Deliveries;
        Live(run, 10);

        Assert.True(house.Trip is null || house.Trip.Npc == run.Marina.Id.Value);
        Assert.Equal(house.Trip is { Delivery: false } ? 1 : 0, world.Food!.Out);
        Assert.True(house.BigRuns + house.TopUps + house.Deliveries > runs, "a casa não voltou ao mercado");
    }

    /// <summary>De hora em hora (os séculos) a passada corre antes dos eventos da última hora: a volta de minutos atrás ainda vai chegar, e a compra dela entra na despensa.</summary>
    [Fact]
    public void Hour_by_hour_a_trip_that_is_about_to_return_is_not_dropped()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 275;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        int ended = 0, kept = 0;
        for (int hour = 0; hour < 24 * 15; hour++)
        {
            var before = world.Food?.Houses.Where(h => h.Trip is { Delivery: false, Meal: null }).ToDictionary(h => h.Household, h => (h.Trip!, h.LastRunMs)) ?? [];
            clock.Run(world, 1);
            foreach (var h in world.Food!.Houses)
                if (before.TryGetValue(h.Household, out var was) && h.Trip != was.Item1 && !(was.Item1 is { Fair: true, Carried: 0, Basic: 0 } && h.FairEmpty > 0)) // #1122: a feira sem nada não conta como compra
                {
                    ended++;
                    if (h.LastRunMs > was.LastRunMs) kept++;
                }
        }

        Assert.True(ended >= 3, $"só {ended} idas em quinze dias");
        Assert.Equal(ended, kept);
    }
}
