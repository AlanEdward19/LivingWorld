using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#639 (AD-411): a flora não atravessa casa. A árvore da regra natural só existe se a copa (o disco do raio da espécie e da idade em
/// volta do tronco, visto de cima) fica fora da planta de todo prédio; o cliente esconde a mesma árvore pela zona 1×1 que o motor manda.</summary>
public class TreeCrownPlacementTests
{
    private static List<(long X0, long Y0, long X1, long Y1)> Footprints(LivingWorld.Simulation.Core.WorldState world)
    {
        var boxes = new List<(long, long, long, long)>();
        foreach (var b in world.Buildings)
        {
            if (b.Position is not { } o) continue;
            foreach (var f in BuildingFootprintGenerator.Generate(b))
            {
                long x = (o.X + f.Cell.X) * (long)FinePose.PerCell, y = (o.Y + f.Cell.Y) * (long)FinePose.PerCell;
                boxes.Add((x, y, x + FinePose.PerCell, y + FinePose.PerCell));
            }
        }
        return boxes;
    }

    [Theory]
    [InlineData("cidade-media", 4242UL)]
    [InlineData("vila-pequena", 1UL)]
    [InlineData("grande-metropole", 3UL)]
    public void No_tree_crown_reaches_into_a_building(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var boxes = Footprints(world);
        int trees = 0;
        foreach (var cell in world.Map.Cells)
        {
            if (PlayerNature.TreeAt(world, cell.Coord) is not { } tree) continue;
            trees++;
            double r = PlayerNature.CrownRadiusMeters(cell.Coord) / WorldScale.CellMeters * FinePose.PerCell;
            foreach (var (x0, y0, x1, y1) in boxes)
            {
                double dx = tree.FineX < x0 ? x0 - tree.FineX : tree.FineX > x1 ? tree.FineX - x1 : 0;
                double dy = tree.FineY < y0 ? y0 - tree.FineY : tree.FineY > y1 ? tree.FineY - y1 : 0;
                Assert.False(dx * dx + dy * dy < r * r, $"{period}: a copa da árvore de {cell.Coord} ({r / FinePose.PerCell:F1} células) entra num prédio");
            }
        }
        Assert.True(trees > 100, $"{period}: ainda há mata em volta ({trees} árvores)");
    }

    [Fact]
    public void The_client_gets_a_one_cell_zone_for_each_tree_the_crown_rule_removes()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var crowded = PlayerNature.Clear(world).Where(z => z.Width == 1 && z.Height == 1).ToList();
        Assert.NotEmpty(crowded); // a vila tem casas na beira da mata: a regra tira árvores ali
        Assert.All(crowded, z =>
        {
            var cell = new CellCoord(z.X, z.Y);
            Assert.True(PlayerNature.CellHash(cell) < PlayerNature.TreeChance, "a regra natural poria árvore ali");
            Assert.Null(PlayerNature.TreeAt(world, cell));
        });
        Assert.Equal(crowded.Count, crowded.Distinct().Count());
    }

    [Fact]
    public void The_crown_is_the_catalog_width_of_the_tree_height()
    {
        var rules = TreeGrowthRules.Default;
        foreach (var s in rules.Species)
        {
            double h = rules.HeightMeters(s, 0.9);
            Assert.Equal(h * (s.Conifer ? rules.ConiferCrownSpread : rules.BroadleafCrownSpread), rules.CrownRadiusMeters(s, 0.9), 9);
        }
        Assert.Equal(25 * 0.3, rules.MaxCrownRadiusMeters(), 9);
    }
}
