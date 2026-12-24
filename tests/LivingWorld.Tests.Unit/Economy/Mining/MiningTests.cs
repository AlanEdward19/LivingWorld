using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Economy.Mining;

/// <summary>#308 (ADR-0072): a mineração lê a camada: o mineiro acha o veio pelo sinal, cava solo e rocha, tira minério finito e segue o veio.</summary>
public class MiningTests
{
    [Fact]
    public void Miners_find_the_vein_by_the_layer_and_the_forge_works_with_the_ore()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 24 * 60);

        var mine = world.Mines!.Of(MountainVillage.MineOf(world).Id.Value)!;
        var geology = world.Map.Geology!;
        Assert.True(mine.Cuts[0].Shaft);
        Assert.All(mine.Cuts, cut =>
        {
            var vein = geology.VeinAt(cut.Cell);
            Assert.NotNull(vein); // só se cava onde a geologia pôs o veio
            Assert.Equal(MountainVillage.Ore, vein.Value.Ore.ResourceId);
            Assert.Equal(vein.Value.DepthM, cut.DepthCm / 100.0, 2);
        });
        long extracted = mine.Cuts.Sum(c => geology.VeinAt(c.Cell)!.Value.Units - c.Left);
        Assert.True(extracted > 0, "saiu minério da terra");
        var forge = world.Workplaces.Single(w => w.LocationType.Id == MountainVillage.ForgeType);
        long stored = MountainVillage.MineOf(world).Stock.GetValueOrDefault(new ResourceType(MountainVillage.Ore));
        Assert.True(forge.Stock.GetValueOrDefault(new ResourceType(MountainVillage.Ore)) > 0, "a ferraria comprou o minério da mina");
        Assert.True(stored < extracted, "parte do que saiu já foi vendida");
    }

    [Fact]
    public void The_shaft_costs_work_before_the_first_ore()
    {
        var (world, _) = MountainVillage.Load();
        Assert.Empty(MountainVillage.Shift(world, 0.05)); // meia hora: ainda é solo
        var face = world.Mines!.Of(MountainVillage.MineOf(world).Id.Value)!.Cuts.Single();
        Assert.True(face.WorkLeft > 0 && face.WorkLeft < face.Work);
        long shaft = face.WorkLeft / 1000 + 1;
        var after = MountainVillage.Shift(world, shaft + 2);
        Assert.True(after[MountainVillage.Ore] > 0);
    }

    [Fact]
    public void Ore_is_finite_and_a_spent_mine_stops_hiring()
    {
        var (world, _) = MountainVillage.Load(root => root["Recipes"]!["3"]!["Mine"]!["ReachM"] = 40);
        var mine = MountainVillage.MineOf(world);
        long total = 0;
        for (int turn = 0; turn < 4000 && !MineWorks.IsSpent(world, mine); turn++)
            total += MountainVillage.Shift(world, 25).GetValueOrDefault(MountainVillage.Ore);

        Assert.True(MineWorks.IsSpent(world, mine));
        var geology = world.Map.Geology!;
        var cuts = world.Mines!.Of(mine.Id.Value)!.Cuts;
        Assert.Equal(cuts.Sum(c => (long)geology.VeinAt(c.Cell)!.Value.Units), total); // nem uma unidade a mais do que a terra tinha
        Assert.Equal(cuts.Count, cuts.Select(c => c.Cell).Distinct().Count());
        Assert.False(LivingWorld.Simulation.Economy.Production.ToolMechanic.NeedsHands(world, mine));
        Assert.Empty(MountainVillage.Shift(world, 25));
    }

    [Fact]
    public void Galleries_follow_the_vein_from_the_neighbouring_cell()
    {
        var (world, _) = MountainVillage.Load();
        for (int turn = 0; turn < 60; turn++) MountainVillage.Shift(world, 6);
        var cuts = world.Mines!.Of(MountainVillage.MineOf(world).Id.Value)!.Cuts;
        Assert.Contains(cuts, c => !c.Shaft);
        for (int i = 1; i < cuts.Count; i++)
            if (!cuts[i].Shaft)
                Assert.Contains(cuts.Take(i), c => Math.Max(Math.Abs(c.X - cuts[i].X), Math.Abs(c.Y - cuts[i].Y)) == 1);
    }

    [Fact]
    public void A_full_depot_leaves_the_ore_in_the_ground()
    {
        var (world, _) = MountainVillage.Load();
        var mine = MountainVillage.MineOf(world);
        var ore = new ResourceType(MountainVillage.Ore);
        long capacity = world.EconomyRules.CapacityOf(ore, mine.LocationType);
        mine.Deposit(ore, capacity, world.EconomyRules);
        for (int turn = 0; turn < 20; turn++) Assert.False(MountainVillage.Shift(world, 6).ContainsKey(MountainVillage.Ore));
        var face = world.Mines!.Of(mine.Id.Value)!.Cuts.Single();
        Assert.Equal(world.Map.Geology!.VeinAt(face.Cell)!.Value.Units, face.Left);
    }

    [Fact]
    public void Hard_rock_and_water_make_the_shaft_dearer()
    {
        var (world, _) = MountainVillage.Load();
        var g = world.Map.Geology!;
        var rules = MountainVillage.RecipeOf(world).Mine!;
        var dry = world.Map.Cells.Select(c => c.Coord).First(c => !g.IsWater(c) && g.WaterTableM(c) > 8);
        Assert.True(MineWorks.ShaftWork(g, dry, 8, rules) > 1.5 * MineWorks.ShaftWork(g, dry, 4, rules), "a rocha do fundo custa mais que o solo de cima");
        var wet = world.Map.Cells.Select(c => c.Coord).First(c => !g.IsWater(c) && g.WaterTableM(c) < 2);
        Assert.True(MineWorks.ShaftWork(g, wet, 8, rules) > MineWorks.ShaftWork(g, wet, 8, rules with { FloodedExtraWork = 0 }));
    }

    [Fact]
    public void The_mine_house_stands_by_the_vein_and_miners_work_at_the_mouth()
    {
        var (world, clock) = MountainVillage.Load();
        var mine = MountainVillage.MineOf(world);
        var mouth = MineWorks.Prospect(world, null, mine.Location, MountainVillage.RecipeOf(world), MountainVillage.RecipeOf(world).Mine!)!.Value;
        Assert.True(Distance(mine.Location, mouth) < 25, $"casa em {mine.Location}, veio em {mouth}");

        bool seen = false;
        for (int hour = 0; hour < 24 * 60 && !seen; hour++)
        {
            clock.Run(world, 1);
            if (world.Mines?.Of(mine.Id.Value)?.Mouth is not { } open) continue;
            seen = mine.Employees.Any(id => world.FindNpc(id) is { } npc && StandOf(world, npc) is { } stand && Distance(stand, open) <= 5);
        }
        Assert.True(seen, "alguém trabalha na boca da mina");
    }

    [Fact]
    public void The_mine_survives_the_save_and_the_same_seed_digs_the_same()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 24 * 40);
        Assert.NotNull(world.Mines);
        var (again, clock2) = MountainVillage.Load();
        clock2.Run(again, 24 * 40);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(world.Mines!.Mines.Single().Cuts.Count, restored.Mines!.Mines.Single().Cuts.Count);
        clock.Run(world, 24 * 5);
        clock2.Run(restored, 24 * 5);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
    }

    [Fact]
    public void A_world_without_subsoil_has_no_mine_book()
    {
        var (world, clock) = MountainVillage.Load(root =>
        {
            root["Relief"]!.AsObject().Remove("Subsoil");
            root["Recipes"]!["3"]!.AsObject().Remove("Mine");
        });
        clock.Run(world, 24 * 3);
        Assert.Null(world.Mines);
        Assert.DoesNotContain("\"Mines\"", WorldSnapshot.Serialize(world));
        Assert.DoesNotContain("\"Mine\"", WorldSnapshot.Serialize(world));
    }

    [Theory]
    [InlineData("""{ "DigM3PerWorkerDay": 0 }""", "Recipes[3].Mine.DigM3PerWorkerDay")]
    [InlineData("""{ "ReachM": -5 }""", "Recipes[3].Mine.ReachM")]
    [InlineData("""{ "Fundo": 5 }""", "Recipes[3].Mine")]
    public void An_invalid_mine_fails_naming_the_field(string block, string field)
    {
        var root = MountainVillage.Scenario();
        root["Recipes"]!["3"]!["Mine"] = JsonNode.Parse(block);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    /// <summary>A célula do mundo em que quem está no posto de trabalho fica de pé.</summary>
    private static CellCoord? StandOf(WorldState world, LivingWorld.Domain.Population.Npc npc) =>
        npc.Interior is { } inside && world.FindBuilding(inside.Building)?.Position is { } origin
            ? new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y) : null;

    private static double Distance(CellCoord a, CellCoord b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
