using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#251 (AD-368): com uma família por casa, a cidade do menu cresce abrindo lote novo na borda. A semeadura reserva o lote de
/// cada família no alcance da vila que nasce; se esse alcance fosse o de antes (2,5 × √população, de duas famílias por casa), a
/// semeadura ocupava todos os lotes e os casais novos ficavam de favor para sempre ("sem-lote": nenhuma obra em cinco anos, 9 casais
/// de favor na cidade média, semente 7). Com o alcance da casa de uma família (3,5), cada casal novo acha lote e ergue a casa.</summary>
[Trait("Category", "Scenario")]
public class HouseLotsGrowthTests
{
    [Fact]
    public void New_couples_of_a_menu_city_find_a_street_lot_and_build_their_own_house()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        int houses = HouseLotStats.Measure(world).Houses;
        for (int quarter = 1; quarter <= 12; quarter++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth * 3);
            foreach (var household in world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value))
            {
                string why = BuildWorks.WhyNoHouse(world, household);
                Assert.False(why.StartsWith("sem-lote", StringComparison.Ordinal), $"trimestre {quarter}, domicílio {household.Id.Value}: {why}");
            }
        }

        var stats = HouseLotStats.Measure(world);
        Assert.True(stats.Houses > houses, $"a cidade não abriu lote novo em três anos ({houses} → {stats.Houses} casas)");
        Assert.Equal(0, stats.Homeless);
    }
}
