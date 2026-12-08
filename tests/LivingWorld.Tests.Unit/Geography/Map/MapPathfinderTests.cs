using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Spatial;

namespace LivingWorld.Tests.Unit.Geography.Map;

/// <summary>Fase 2, task 3: pathfinding mínimo entre locais — base de rota comercial
/// (Fase 5) e migração (Fase 8).</summary>
public class MapPathfinderTests
{
    private static readonly GeographyCatalog Catalog = new(TerrainIds: [1, 2], BiomeIds: [], ResourceIds: []);
    private static readonly CostWeights Cost = new(
        Base: 1.0, AltitudeWeight: 0.0, TerrainWeight: new Dictionary<int, double> { [1] = 1.0, [2] = 5.0 });

    [Fact]
    public void Shortest_cost_between_adjacent_cells_equals_the_direct_movement_cost()
    {
        var map = FlatMap(3, 3, terrainId: 1);
        var a = new CellCoord(0, 0);
        var b = new CellCoord(1, 0);

        var result = MapPathfinder.ShortestCost(map, a, b);

        Assert.True(result.IsSuccess);
        Assert.Equal(MovementCost.Between(map, a, b), result.Value, precision: 9);
    }

    [Fact]
    public void Shortest_cost_routes_around_expensive_terrain_instead_of_through_it()
    {
        // coluna do meio (x=1) é toda terreno caro; o caminho ótimo desvia por y=2.
        var map = BuildMap(3, 3, coord => coord.X == 1 && coord.Y < 2 ? 2 : 1);
        var start = new CellCoord(0, 0);
        var goal = new CellCoord(2, 0);

        var direct = MovementCost.Between(map, start, new CellCoord(1, 0)) + MovementCost.Between(map, new CellCoord(1, 0), goal);
        var result = MapPathfinder.ShortestCost(map, start, goal);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value < direct);
    }

    [Fact]
    public void Start_outside_the_grid_fails_naming_the_field()
    {
        var map = FlatMap(2, 2, terrainId: 1);

        var result = MapPathfinder.ShortestCost(map, new CellCoord(-1, -1), new CellCoord(0, 0));

        Assert.False(result.IsSuccess);
        Assert.Contains("start", result.Error);
    }

    [Fact]
    public void Shortest_path_returns_each_deterministic_adjacent_step_around_expensive_terrain()
    {
        var map = BuildMap(3, 3, coord => coord.X == 1 && coord.Y < 2 ? 2 : 1);

        var first = MapPathfinder.ShortestPath(map, new CellCoord(0, 0), new CellCoord(2, 0));
        var second = MapPathfinder.ShortestPath(map, new CellCoord(0, 0), new CellCoord(2, 0));

        Assert.True(first.IsSuccess, first.Error);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(new CellCoord(0, 0), first.Value![0]);
        Assert.Equal(new CellCoord(2, 0), first.Value[^1]);
        Assert.All(first.Value.Zip(first.Value.Skip(1)), pair =>
            Assert.InRange(Math.Max(Math.Abs(pair.First.X - pair.Second.X), Math.Abs(pair.First.Y - pair.Second.Y)), 1, 1));
        Assert.DoesNotContain(new CellCoord(1, 0), first.Value);
    }

    /// <summary>AD-287 (#245): a grade densa de componentes responde como a busca de vizinhos: buracos no mapa separam (ou não, pela
    /// diagonal) e célula inexistente não alcança nada.</summary>
    [Fact]
    public void Is_reachable_follows_the_components_of_a_map_with_holes()
    {
        // 5×3 com a coluna x=2 vazia separa; só (2,0) e (2,1) vazias deixam passar pela diagonal de (2,2)
        var split = Holed(5, 3, c => c.X == 2);
        var bridged = Holed(5, 3, c => c.X == 2 && c.Y < 2);

        Assert.Equal(
            (true, false, false, true, false),
            (MapPathfinder.IsReachable(split, new CellCoord(0, 0), new CellCoord(1, 2)),
             MapPathfinder.IsReachable(split, new CellCoord(0, 0), new CellCoord(4, 0)),
             MapPathfinder.IsReachable(split, new CellCoord(0, 0), new CellCoord(2, 1)),
             MapPathfinder.IsReachable(bridged, new CellCoord(0, 0), new CellCoord(4, 0)),
             MapPathfinder.IsReachable(bridged, new CellCoord(0, 0), new CellCoord(9, 9))));
    }

    /// <summary>AD-287 (#245): célula fora de Width × Height (mapa que não é grade cheia) cai no rótulo por dicionário, com a mesma resposta.</summary>
    [Fact]
    public void Is_reachable_answers_by_the_cells_even_when_one_lies_outside_the_declared_size()
    {
        var cells = new[] { new CellCoord(0, 0), new CellCoord(1, 0), new CellCoord(3, 0) }
            .Select(c => MapCell.WithDerivedTemperature(c, new TerrainType(1), default, altitude: 0, hasWater: false, [])).ToList();
        var map = new WorldMap(2, 1, 1, Catalog, Cost, cells, [], []);

        Assert.Equal(
            (true, false),
            (MapPathfinder.IsReachable(map, new CellCoord(0, 0), new CellCoord(1, 0)),
             MapPathfinder.IsReachable(map, new CellCoord(0, 0), new CellCoord(3, 0))));
    }

    private static WorldMap Holed(int width, int height, Func<CellCoord, bool> hole)
    {
        var cells = new List<MapCell>();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (!hole(new CellCoord(x, y)))
                    cells.Add(MapCell.WithDerivedTemperature(new CellCoord(x, y), new TerrainType(1), default, altitude: 0, hasWater: false, []));
        return new WorldMap(width, height, 1, Catalog, Cost, cells, [], []);
    }

    private static WorldMap FlatMap(int width, int height, int terrainId) => BuildMap(width, height, _ => terrainId);

    private static WorldMap BuildMap(int width, int height, Func<CellCoord, int> terrainOf)
    {
        var cells = new List<MapCell>();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var coord = new CellCoord(x, y);
                cells.Add(MapCell.WithDerivedTemperature(
                    coord, new TerrainType(terrainOf(coord)), default, altitude: 0, hasWater: false, []));
            }
        var regions = RegionGrid.Partition(width, height, regionSize: Math.Max(width, height));
        return WorldMap.Create(width, height, seed: 1, Catalog, Cost, cells, regions, []).Value!;
    }
}
