using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#659 (AD-421): a planta do mundo do menu é rua, quintal e largo, não fileiras com becos de 1,5 m. Sem as poças (#637) o
/// planejador adensava a terra seca: o fundo de uma fileira ficava a 1 célula da frente da outra, as vielas tinham 1 célula e a forja do
/// miolo cobria o largo. O vão vem do dado (<c>RowGapCells</c>, <c>LaneWidthCells</c>), igual em todo mundo e período, e não da água.</summary>
public class VillageStreets659Tests
{
    [Theory]
    [InlineData("cidade-media", 4242UL)] // a Vila do reel
    [InlineData("cidade-media", 7UL)]
    [InlineData("grande-metropole", 3UL)] // a Cidade da praça do reel
    public void A_menu_town_is_streets_yards_and_an_open_square_with_every_door_reachable(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var plan = StreetLayoutStats.Measure(world);
        string at = plan.Line($"{period} {seed}");
        Assert.True(plan.Buildings > 0, at);
        // nenhuma fileira olha para a outra a menos de 2 células (3 m): entre elas há rua ou quintal, não beco
        Assert.True(plan.RowGaps == 0, at);
        // toda porta que dá para rua dá para rua de 2 células ou mais (carroça, duas pessoas lado a lado)
        Assert.True(plan.NarrowFronts == 0, at);
        // o largo é aberto (nenhum prédio sobre ele) e tem 9 × 9 células (13,5 m) ou mais
        Assert.True(plan.SquareOpen == plan.SquareCells && plan.SquareCells >= 81, at);
        // quintal ou horta atrás de nove casas em dez (a casa do pobre pode não ter)
        Assert.True(plan.WithYard * 10 >= plan.Dwellings * 9, at);
        // e a gente chega a todo prédio: a pé pela planta e pela rota do motor até o largo
        Assert.True(plan.Unreachable == 0, at);
        var layout = CityLayoutStats.Measure(world);
        Assert.Equal(0, layout.DoorsBlocked);
        Assert.Equal(0, layout.Overlapping);
        foreach (var city in world.ActiveCities())
            foreach (var (building, origin, _) in CityStreets.Placed(world, city))
                Assert.True(double.IsFinite(StreetRoutes.CostOf(world, origin, city.Location).Cost), $"{at}: prédio {building.Id} sem rota até o largo");
    }

    [Fact]
    public void Without_the_row_gap_and_the_lane_width_the_rows_close_into_alleys_again()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("cidade-media"))!;
        root["Seed"] = 4242UL;
        var cityLayout = root["CityLayout"]!.AsObject();
        cityLayout["RowGapCells"] = 0;
        cityLayout["LaneWidthCells"] = 1;
        var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var plan = StreetLayoutStats.Measure(world);
        Assert.True(plan.RowGaps > 0 && plan.NarrowFronts > 0, plan.Line("sem o vão"));
    }
}
