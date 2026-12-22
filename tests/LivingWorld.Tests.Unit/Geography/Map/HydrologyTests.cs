using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Geography.Map;

/// <summary>#637 (AD-411): a água do mapa procedural é a de um lugar (um riacho na mata da borda e nascentes raras), não 10% das células
/// sorteadas uma a uma (na escala de 1,5 m por célula, uma poça a cada 15 m², em toda rua).</summary>
public class HydrologyTests
{
    private static readonly GeographyCatalog Catalog = new(TerrainIds: [1, 2, 3], BiomeIds: [1, 2], ResourceIds: [1]);
    private static readonly CostWeights Cost = new(Base: 1.0, AltitudeWeight: 0.5, TerrainWeight: new Dictionary<int, double>());

    private static List<List<CellCoord>> Pieces(WorldMap map)
    {
        var water = map.Cells.Where(c => c.HasWater).Select(c => c.Coord).ToHashSet();
        var seen = new HashSet<CellCoord>();
        var pieces = new List<List<CellCoord>>();
        foreach (var start in water.OrderBy(c => (c.Y, c.X)))
        {
            if (!seen.Add(start)) continue;
            var piece = new List<CellCoord> { start };
            for (int k = 0; k < piece.Count; k++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var next = new CellCoord(piece[k].X + dx, piece[k].Y + dy);
                        if (water.Contains(next) && seen.Add(next)) piece.Add(next);
                    }
            pieces.Add(piece);
        }
        return pieces;
    }

    [Theory]
    [InlineData(4242UL, 105)]
    [InlineData(2UL, 105)]
    [InlineData(3UL, 170)]
    [InlineData(1UL, 55)]
    [InlineData(7UL, 40)]
    public void Water_is_one_brook_at_the_edge_and_a_few_rare_springs(ulong seed, int side)
    {
        var map = MapGenerator.Generate(seed, side, side, 8, Catalog, Cost, []).Value!;
        var pieces = Pieces(map);
        int springs = Math.Max(1, (int)Math.Round((double)side * side / Hydrology.SpringAreaCells, MidpointRounding.AwayFromZero));
        var brooks = pieces.Where(p => p.Count > 4).ToList();
        var small = pieces.Where(p => p.Count <= 4).ToList();
        Assert.Single(brooks); // um riacho só, ligado de ponta a ponta
        Assert.True(small.Count <= springs, $"seed {seed}: {small.Count} fontes para {springs} da regra");
        Assert.All(small, p => Assert.Single(p)); // a nascente é uma célula
        var brook = brooks[0];
        bool alongX = brook.Select(c => c.X).Distinct().Count() == side;
        Assert.True(alongX || brook.Select(c => c.Y).Distinct().Count() == side, "o riacho atravessa o mapa de uma borda à outra");
        int band = (int)(side * Hydrology.BrookBand);
        Assert.All(brook, c => Assert.True(
            alongX ? c.Y <= band || c.Y >= side - 1 - band : c.X <= band || c.X >= side - 1 - band,
            $"seed {seed}: o riacho corre na mata da borda, não no miolo da vila ({c})"));
        for (int i = 0; i < small.Count; i++)
            for (int j = i + 1; j < small.Count; j++)
            {
                long dx = small[i][0].X - small[j][0].X, dy = small[i][0].Y - small[j][0].Y;
                Assert.True(dx * dx + dy * dy >= (long)Hydrology.SpringSpacingCells * Hydrology.SpringSpacingCells, "nascentes afastadas");
            }
        double share = map.Cells.Count(c => c.HasWater) / (double)map.Cells.Count;
        Assert.True(share < 0.06, $"seed {seed}: {share:P1} do mapa é água (antes ~10%, uma poça a cada 15 m²)");
    }

    [Fact]
    public void Small_map_has_one_spring_and_no_brook()
    {
        var map = MapGenerator.Generate(5, 10, 10, 5, Catalog, Cost, []).Value!;
        Assert.Equal(1, map.Cells.Count(c => c.HasWater));
    }

    [Fact]
    public void The_water_does_not_shift_the_other_draws_of_the_generator()
    {
        // a mesma sequência de antes para terreno, bioma, altitude e recursos: o sorteio da água segue consumido
        var map = MapGenerator.Generate(42, 12, 9, 4, Catalog, Cost, []).Value!;
        var rng = new WorldRng(42);
        int[] terrains = [1, 2, 3], biomes = [1, 2];
        foreach (var cell in map.Cells.OrderBy(c => (c.Coord.Y, c.Coord.X)))
        {
            Assert.Equal(terrains[(int)(rng.NextDouble() * 3)], cell.Terrain.Id);
            Assert.Equal(biomes[(int)(rng.NextDouble() * 2)], cell.Biome.Id);
            Assert.Equal((int)(rng.NextDouble() * 10), cell.Altitude);
            _ = rng.NextDouble();
            bool has = rng.NextDouble() < 0.3;
            if (has) _ = rng.NextDouble();
            Assert.Equal(has, cell.Resources.Count > 0);
        }
    }

    /// <summary>A âncora do assentamento (a praça) fica seca: a vila de código nasce no canto (5, 5), dentro da faixa do riacho de dois lados;
    /// o riacho corre do outro lado e nenhuma nascente brota a menos de <see cref="Hydrology.KeepDryCells"/> dela.</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(3UL)]
    [InlineData(42UL)]
    [InlineData(4242UL)]
    public void The_village_anchor_stays_dry(ulong seed)
    {
        var world = ScenarioRunner.Create(seed).World;
        var anchor = ScenarioRunner.DefaultVillageLocation;
        Assert.Equal(anchor, world.ActiveCities().First().Location);
        Assert.DoesNotContain(world.Map.Cells, c => c.HasWater
            && (long)(c.Coord.X - anchor.X) * (c.Coord.X - anchor.X) + (long)(c.Coord.Y - anchor.Y) * (c.Coord.Y - anchor.Y)
               < (long)Hydrology.KeepDryCells * Hydrology.KeepDryCells);
        int far = world.Map.Width - 1 - (int)(world.Map.Width * Hydrology.BrookBand); // o riacho na faixa do sul ou do leste
        Assert.Contains(world.Map.Cells, c => c.HasWater && (c.Coord.X >= far || c.Coord.Y >= far));
    }

    [Fact]
    public void Same_seed_same_water_and_another_seed_other_water()
    {
        bool[] a = Hydrology.Generate(9, 80, 80), b = Hydrology.Generate(9, 80, 80), c = Hydrology.Generate(10, 80, 80);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    /// <summary>A Vila do menu (semente 4242, a do gameplay-reel): antes 718 manchas de água (700 de até 4 células) em 105 × 105 células;
    /// agora o riacho e 4 nascentes, e toda casa tem água a pé no raio da busca (a mais longe a dezenas de metros).</summary>
    [Fact]
    public void The_menu_village_has_a_handful_of_waters_and_every_home_still_reaches_one()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var pieces = Pieces(world.Map);
        Assert.InRange(pieces.Count, 2, 6);
        int radius = world.NaturalWaterRules.Fetch.RadiusCells;
        foreach (var home in world.Households.Where(h => !h.IsEmpty))
            Assert.NotEmpty(WaterIndex.Within(world.Map, home.Location, radius));
    }
}
