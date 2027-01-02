using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Tests.Unit.Invention;

public class TripModelTests
{
    [Fact]
    public void Carrying_more_each_trip_can_pay_for_building_the_larger_cart()
    {
        var cheap = TripModel.Run(90_000, 30_000, 120, 240);
        var large = TripModel.Run(90_000, 50_000, 120, 480);

        Assert.Equal((3, 2), (cheap.Trips, large.Trips));
        Assert.True(TripModel.Prefers(large, cheap));
    }

    [Fact]
    public void Extra_capacity_is_not_worth_building_when_it_saves_no_trip()
    {
        var cheap = TripModel.Run(90_000, 45_000, 120, 240);
        var large = TripModel.Run(90_000, 60_000, 120, 480);

        Assert.Equal(cheap.Trips, large.Trips);
        Assert.True(TripModel.Prefers(cheap, large));
    }

    [Fact]
    public void The_trial_stops_after_eight_trips_and_shows_what_still_needs_carrying()
    {
        var tiny = TripModel.Run(90_000, 5_000, 120, 60);
        var useful = TripModel.Run(90_000, 20_000, 120, 480);

        Assert.Equal(8, tiny.Trips);
        Assert.Equal(50_000, tiny.LeftGrams);
        Assert.True(TripModel.Prefers(useful, tiny));
    }

    [Fact]
    public void A_trial_accounts_for_all_cargo_across_seeded_combinations()
    {
        for (ulong seed = 1; seed <= 16; seed++)
        {
            var rng = new WorldRng(seed);
            for (int sample = 0; sample < 16; sample++)
            {
                long grams = 1000 + (long)(rng.NextDouble() * 150_000);
                long capacity = 1000 + (long)(rng.NextDouble() * 50_000);
                int travel = 15 + (int)(rng.NextDouble() * 180);
                int build = 60 + (int)(rng.NextDouble() * 1200);
                var result = TripModel.Run(grams, capacity, travel, build);
                long needed = (grams + capacity - 1) / capacity;

                Assert.Equal(Math.Min(needed, 8), result.Trips);
                Assert.Equal(needed <= 8, result.Finished);
                Assert.Equal(Math.Max(0, grams - result.Trips * capacity), result.LeftGrams);
                Assert.Equal(build + 4L * result.Trips * travel, result.TotalMinutes);
            }
        }
    }
}
