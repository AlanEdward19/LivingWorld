using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Climate;

/// <summary>Ao sul do equador as regras que fixam um mês pela estação leem a estação do lugar. Antes a vila semeava em outubro, no começo do
/// calor: no sul frio não colhia nada, no ameno colhia em julho, no meio do inverno. As duas sementes são do menu.</summary>
public sealed class SouthernSeasonsTests
{
    private const ulong NorthernSeed = 2, SouthernSeed = 612;

    [Fact]
    public void The_season_the_day_and_the_crop_year_follow_the_hemisphere()
    {
        WorldState north = MenuWorlds.Load("vila-pequena", NorthernSeed).World, south = MenuWorlds.Load("vila-pequena", SouthernSeed).World;
        Assert.True(north.ClimateRules.Weather!.LatitudeDeg > 30 && south.ClimateRules.Weather!.LatitudeDeg < -30);
        long july = 6 * north.Calendar.HoursPerMonth;
        Assert.Equal(north.CurrentDate, north.SeasonDate());
        Assert.Equal((0, 6), (south.CurrentDate.Month, south.SeasonDate().Month));
        Assert.Equal((0L, 0L), (north.ClimateYearOf(july - 1), north.ClimateYearOf(july)));
        Assert.Equal((0L, 1L), (south.ClimateYearOf(july - 1), south.ClimateYearOf(july))); // o inverno do sul abre o ano da safra
        Assert.Equal(0.5, WeatherRules.Default.SeasonalDay(0.5, 360));
        Assert.Equal(180.5, (WeatherRules.Default with { LatitudeDeg = -30 }).SeasonalDay(0.5, 360));
    }

    /// <summary>Em vinte meses: colheita no verão, semeadura no outono e a segunda colheita no verão seguinte; dia curto e frio no inverno.</summary>
    [Theory]
    [InlineData(NorthernSeed, new[] { 6, 7 }, new[] { 9, 10 }, 0, 6)]
    [InlineData(SouthernSeed, new[] { 0, 1 }, new[] { 3, 4 }, 6, 0)]
    public void The_village_sows_in_autumn_and_reaps_in_summer(ulong seed, int[] reaping, int[] sowing, int winter, int summer)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        SortedSet<int> reaped = [], sown = [];
        var harvests = new HashSet<long>();
        double[] light = new double[12], warmth = new double[12];
        long seeded = world.CropBatches.Sum(c => c.LastSeedSown), made = 0;
        for (int day = 0; day < 20 * world.Calendar.DaysPerMonth; day++)
        {
            int month = world.CurrentDate.Month;
            long year = world.ClimateYearOf(world.CurrentDate.TotalHours);
            clock.Run(world, world.Calendar.HoursPerDay);
            long nowSeeded = world.CropBatches.Sum(c => c.LastSeedSown), nowMade = world.ResourceProduced.GetValueOrDefault(food) - (world.Wildlife?.EatenUnits ?? 0); // #167: a carne na panela não é colheita
            if (nowSeeded > seeded) sown.Add(month);
            if (nowMade > made) { reaped.Add(month); harvests.Add(year); }
            (seeded, made) = (nowSeeded, nowMade);
            if (day < world.Calendar.DaysPerMonth * 12) { light[month] += world.Weather!.DaylightMinutes; warmth[month] += world.Weather.Regions[0].MeanCenti; }
        }
        Assert.Subset(reaping.ToHashSet(), reaped);
        Assert.Subset(sowing.ToHashSet(), sown);
        Assert.NotEmpty(sown);
        Assert.Equal(2, harvests.Count);
        Assert.True(light[winter] < 0.75 * light[summer], $"luz {light[winter] / 1800:F1} h contra {light[summer] / 1800:F1} h");
        Assert.True(warmth[winter] < warmth[summer] - 5 * 3000, $"{warmth[winter] / 3000:F0} °C contra {warmth[summer] / 3000:F0} °C");
    }
}
