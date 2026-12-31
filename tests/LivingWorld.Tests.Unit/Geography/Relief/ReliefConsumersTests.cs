using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308: quem lê o relevo e o solo: construção, rota, lavoura e abrigo.</summary>
public class ReliefConsumersTests
{
    [Fact]
    public void Houses_and_streets_keep_to_the_buildable_ground()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 24 * 20);
        var steep = world.Map.Cells.Where(c => !world.Map.IsBuildable(c)).Select(c => c.Coord).ToHashSet();
        Assert.NotEmpty(steep);
        Assert.NotEmpty(world.Buildings);
        Assert.DoesNotContain(steep, c => BuildingGroundIndex.Covered(world, c)); // nenhuma planta sobre encosta, água ou brejo
    }

    [Fact]
    public void The_route_goes_around_the_hill_when_climbing_costs_more()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        double straight = 0, route = 0, straightUp = 0, routeUp = 0;
        int compared = 0, around = 0;
        for (int y = 5; y < g.Height - 5; y += 8)
            for (int x = 5; x + 60 < g.Width; x += 8)
            {
                var a = new CellCoord(x, y);
                var b = new CellCoord(x + 60, y);
                var line = Line(a, b);
                double hill = Climb(g, line) - Math.Max(0, g.HeightM(b) - g.HeightM(a));
                if (line.Any(g.IsWater) || hill < 4) continue; // só morro no meio do caminho: o rio é outra conta
                var path = StreetRoutes.PathOf(world, a, b);
                route += StreetRoutes.CostOf(world, a, b).Cost;
                straight += MovementCost.Between(world.Map, a, b) + hill * world.Map.ClimbWeight;
                routeUp += Climb(g, path); straightUp += Climb(g, line);
                if (Climb(g, path) < 0.6 * Climb(g, line)) around++;
                compared++;
            }
        Assert.True(compared >= 6);
        Assert.True(route < straight * 0.95, $"rota {route:F4} h, reta {straight:F4} h");
        Assert.True(routeUp < straightUp, $"rota sobe {routeUp:F0} m, a reta {straightUp:F0} m");
        Assert.True(around > 0, "em algum par a rota contorna o morro e sobe menos de 60% da reta");
    }

    [Fact]
    public void Poor_soil_gives_a_poorer_harvest()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var land = world.Map.Cells.Where(c => !g.IsWater(c.Coord)).Select(c => c.Coord).ToList();
        var valley = land.OrderBy(c => Math.Abs(g.HeightM(c))).ThenBy(c => c.Y).ThenBy(c => c.X).First();
        var ridge = land.OrderByDescending(c => g.HeightM(c)).First();
        double low = g.YieldFactor(valley, 6), high = g.YieldFactor(ridge, 6);
        Assert.True(low > 1.2 * high, $"várzea {low:F2}, crista {high:F2}");
        var farm = world.Workplaces.First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);
        Assert.Equal(g.YieldFactor(farm.Location, 24), CropSystem.SoilFactor(world, farm));

        var (plain, _) = MountainVillage.Load(root => { root["Relief"]!.AsObject().Remove("Subsoil"); root["Recipes"]!["3"]!.AsObject().Remove("Mine"); });
        Assert.Equal(1.0, CropSystem.SoilFactor(plain, plain.Workplaces.First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId)));
    }

    [Fact]
    public void The_homeless_sleep_in_the_nearest_cave()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var mouth = g.CaveMouths[0];
        var npc = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) > 20);
        world.FindHousehold(npc.Household!.Value)!.Evict(0);
        npc.MoveTo(new CellCoord(Math.Clamp(mouth.X + 2, 0, g.Width - 1), mouth.Y), 0);

        var rest = RestPlaceResolver.Resolve(world, npc);
        Assert.Equal(RestPlaceKind.Cave, rest.Kind);
        Assert.InRange(rest.RecoveryEfficiency, world.RestPlaceCatalog.GroundEfficiency + 1e-9, world.RestPlaceCatalog.DwellingEfficiency);
        npc.MoveTo(rest.Location, 0);
        Assert.Equal(rest.Location, RestPlaceResolver.Resolve(world, npc).Location); // chegou: fica
    }

    /// <summary>Metros subidos ao longo do caminho (de quatro em quatro células: o degrau da reta desenhada em grade não é subida).</summary>
    private static double Climb(MapGeology g, IReadOnlyList<CellCoord> path)
    {
        double up = 0;
        int last = 0;
        for (int i = 4; i < path.Count + 3; i += 4)
        {
            int at = Math.Min(i, path.Count - 1);
            up += Math.Max(0, g.HeightM(path[at]) - g.HeightM(path[last]));
            last = at;
        }
        return up;
    }

    private static List<CellCoord> Line(CellCoord a, CellCoord b)
    {
        int steps = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        return Enumerable.Range(0, steps + 1).Select(i => new CellCoord(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps)).ToList();
    }
}
