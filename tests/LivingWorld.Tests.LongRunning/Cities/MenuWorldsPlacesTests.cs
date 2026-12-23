using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#195: aos vinte anos, nos três mundos do menu, quem trabalha mora a menos de uma hora do trabalho e nenhum prédio fica sem rua.
/// Medido: 0,007–0,018 h de casa ao trabalho e 0,007–0,012 h de casa à água.</summary>
[Trait("Category", "Century")] // três mundos × três sementes × 20 anos: roda no --full diário
public class MenuWorldsPlacesTests
{
    private const int Years = 20;
    private const double WorkHours = 1.0;

    [Theory]
    [InlineData("vila-pequena", 1UL)]
    [InlineData("vila-pequena", 2UL)]
    [InlineData("vila-pequena", 7UL)]
    [InlineData("cidade-media", 1UL)]
    [InlineData("cidade-media", 2UL)]
    [InlineData("cidade-media", 7UL)]
    [InlineData("grande-metropole", 1UL)]
    [InlineData("grande-metropole", 2UL)]
    [InlineData("grande-metropole", 7UL)]
    public void After_twenty_years_work_is_near_home_and_every_building_has_a_way_in(string period, ulong seed)
    {
        var (world, clock) = MenuWorlds.Load(period, seed);
        clock.Run(world, Years * world.Calendar.HoursPerYear);

        var walks = new List<double>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Employer is { } e && world.FindWorkplace(e) is { } place && npc.Household is { } h && world.FindHousehold(h) is { } home)
                walks.Add(StreetRoutes.CostOf(world, home.Location, place.Location).Cost);
        Assert.NotEmpty(walks);
        Assert.True(walks.Average() < WorkHours, $"{period} s{seed}: {walks.Average():F3} h de casa ao trabalho");

        foreach (var home in world.Households.Where(h => !h.IsEmpty && !h.IsHomeless))
            Assert.True(WaterFetch.SourceFor(world, home.Location) is not null, $"{period} s{seed}: a casa {home.Id.Value} não tem água ao alcance");

        foreach (var building in world.Buildings)
            if (building.Position is { } at && world.FindCity(building.City) is { } city)
                Assert.True(double.IsFinite(StreetRoutes.CostOf(world, city.Location, at).Cost), $"{period} s{seed}: prédio {building.Id.Value} sem acesso");
    }
}
