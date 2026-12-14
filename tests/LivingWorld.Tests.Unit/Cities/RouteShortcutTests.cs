using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#214: com a vila em metros, "é longe de casa?" vem de muito mais células, quase todas a minutos. Quando o teto do caminho
/// (sem buscar a rota) já cabe no limite, a resposta sai sem a rota e é a mesma da conta inteira.</summary>
public class RouteShortcutTests
{
    [Fact]
    public void A_cell_just_outside_home_is_near_without_computing_the_route_and_the_answer_matches_the_full_count()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, 2);
        int checkedCells = 0;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Household is not null).Take(20))
        {
            var home = world.FindHousehold(npc.Household!.Value)!.Location;
            // a primeira célula a leste fora da casa (dentro da casa a rota é a do cômodo, sem piso nem teto)
            CellCoord? outside = null;
            for (int dx = 1; dx <= 12 && outside is null; dx++)
            {
                var c = new CellCoord(Math.Min(world.Map.Width - 1, home.X + dx), home.Y);
                if (c != home && StreetRoutes.CostCeiling(world, c, home) is not null) outside = c;
            }
            if (outside is not { } near) continue;
            long before = world.RouteState?.Computed ?? 0;
            bool far = Mobility.FartherThan(world, npc, near, home, 1.0, 1);
            Assert.Equal(before, world.RouteState?.Computed ?? 0);
            Assert.False(far);
            Assert.Equal(Mobility.TravelTicks(world, npc, near, home, 1.0, weather: false) > 1, far);
            checkedCells++;
        }
        Assert.True(checkedCells >= 10, $"só {checkedCells} casas conferidas");
    }
}
