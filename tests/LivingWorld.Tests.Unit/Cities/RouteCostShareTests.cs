using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#469 (AD-344): o custo da escala real sem perder realismo — a rota de dentro de casa é a da porta (uma só para todas as
/// células da casa), a planta guardada tem os andares da desenhada, e a poça pequena de 1,5 m se contorna a passo.</summary>
public class RouteCostShareTests
{
    private readonly struct Grid(string[] rows) : IPuddleGrid
    {
        public bool Water(int x, int y) => y >= 0 && y < rows.Length && x >= 0 && x < rows[y].Length && rows[y][x] == '~';
        public bool Free(int x, int y) => y >= 0 && y < rows.Length && x >= 0 && x < rows[y].Length && rows[y][x] != '#';
    }

    /// <summary>A água que se vadeia na grade: 'W' onde ainda conta, '.' no resto.</summary>
    private static string[] Wade(string[] rows)
    {
        int w = rows[0].Length;
        var water = rows.SelectMany(r => r.Select(c => c == '~')).ToArray();
        var wade = new bool[water.Length];
        Puddles.Wade(new Grid(rows), water, w, wade);
        return Enumerable.Range(0, rows.Length).Select(y => new string(Enumerable.Range(0, w).Select(x => wade[y * w + x] ? 'W' : '.').ToArray())).ToArray();
    }

    [Fact]
    public void A_small_puddle_is_walked_around()
    {
        string[] rows = ["..........", "....~~....", "....~.....", ".........."];
        Assert.All(Wade(rows), r => Assert.DoesNotContain('W', r));
    }

    [Fact]
    public void A_stream_is_still_water_on_the_way()
    {
        string[] rows = [".....~....", "....~.....", "....~.....", "...~......", "...~......"];
        Assert.Equal(".....W....", Wade(rows)[0]);
    }

    [Fact]
    public void A_puddle_against_a_wall_or_the_map_edge_leaves_no_way_around()
    {
        string[] rows = ["....#.....", "....~.....", "..........", "~........."];
        var wade = Wade(rows);
        Assert.Equal("....W.....", wade[1]);
        Assert.Equal("W.........", wade[3]);
    }

    [Fact]
    public void The_side_step_is_for_step_sized_cells_only()
    {
        Assert.True(Puddles.SidestepScale(WorldScale.CellBaseHours));
        Assert.False(Puddles.SidestepScale(ScenarioRunner.RegionalCostWeights.Base)); // a célula de ~250 m: a água é lago, contornar é rota
    }

    [Fact]
    public void Every_cell_of_a_house_shares_the_route_out_of_the_door()
    {
        var (world, clock) = ScenarioRunner.Create(3, initialPopulation: 300);
        clock.Run(world, 24 * 5);
        var state = StreetRoutes.StateOf(world);
        var house = world.Buildings.First(b => b.Position is not null
            && BuildingLayoutCache.Of(b).Layout.FloorLayouts[0].Cells.Count(c => BuildingGroundIndex.Covering(world, Cell(b, c.Cell)) == b) >= 2);
        var inside = BuildingLayoutCache.Of(house).Layout.FloorLayouts[0].Cells.Select(c => Cell(house, c.Cell))
            .Where(c => BuildingGroundIndex.Covering(world, c) == house).Distinct().Take(2).ToList();
        var outside = world.Workplaces.Select(w => w.Location).First(l => BuildingGroundIndex.Covering(world, l) != house);

        var first = StreetRoutes.Get(world, inside[0], outside);
        int cached = state.Pairs.Count;
        var second = StreetRoutes.Get(world, inside[1], outside);

        Assert.Equal(first.Cost, second.Cost);
        Assert.Equal(cached, state.Pairs.Count); // a mesma rota guardada: a segunda célula não busca de novo
    }

    [Fact]
    public void The_kept_plan_has_the_floors_of_a_fresh_drawing()
    {
        var (world, _) = ScenarioRunner.Create(3, initialPopulation: 300);
        var house = world.Buildings.First(b => b.Position is not null);
        Assert.Equal(BuildingLayoutCache.Of(house).Layout.Floors, LivingWorld.Domain.Cities.Buildings.BuildingLayoutGenerator.Generate(house).Floors);
    }

    private static CellCoord Cell(LivingWorld.Domain.Cities.Buildings.Building b, CellCoord local) => new(b.Position!.Value.X + local.X, b.Position.Value.Y + local.Y);
}
