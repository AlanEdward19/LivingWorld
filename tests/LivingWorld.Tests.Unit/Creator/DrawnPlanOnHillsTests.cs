using System.Text.Json.Nodes;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Creator;

/// <summary>#46 com o relevo da #308, no "Vale da serra": o prédio desenhado na encosta nasce no patamar do lote; onde não se constrói ele é recusado com
/// o motivo; e o tipo próprio que copia a mina cava como ela.</summary>
public class DrawnPlanOnHillsTests
{
    private const int OwnMine = 100;

    private static JsonObject Workplace(int type, CellCoord at, string? plan)
    {
        var item = JsonNode.Parse($$$"""{"LocationTypeId":{{{type}}},"X":{{{at.X}}},"Y":{{{at.Y}}},"MaxVacancies":2,"Treasury":1000,"Stock":{},"Prices":{}}""")!.AsObject();
        if (plan is not null) item["Plan"] = JsonNode.Parse(plan);
        return item;
    }

    private static string Scenario(Action<JsonObject>? edit = null)
    {
        var root = MountainVillage.Scenario();
        DefaultObjects.AddTo(root);
        edit?.Invoke(root);
        return root.ToJsonString();
    }

    private static WorldState Load(Action<JsonObject>? edit = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(edit));
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static DrawnPlan Shop() => DrawnPlanRules.Read(JsonNode.Parse(DrawnPlanTests.Shop), "Plan").Value!;

    private static List<CellCoord> Ground(CellCoord at) => BuildingFootprintGenerator.Generate(new BuildingId(1), 0, 0, Shop().Shape)
        .Select(c => new CellCoord(at.X + c.Cell.X, at.Y + c.Cell.Y)).ToList();

    /// <summary>O motivo de o desenho não ficar ali: o chão, ou a vila que não chega até lá.</summary>
    private static string? SiteError(WorldState world, CellCoord at) =>
        DrawnPlanRules.SiteError(world, world.Cities.First(), Shop(), at, 0, new BuildingId(world.NextBuildingId))
        ?? DrawnPlanRules.ReachError(world, world.Cities.First(), Shop(), at, 0, new BuildingId(world.NextBuildingId));

    /// <summary>O mundo aberto com o prédio ali o aceita? Na beirada nem sempre: as casas se arrumam em volta dele e a última pode ficar mais longe.</summary>
    private static bool Accepts(CellCoord at) =>
        ScenarioLoaderV2.LoadWorld(Scenario(root => root["Workplaces"]!.AsArray().Add(Workplace(1, at, DrawnPlanTests.Shop)))).IsSuccess;

    [Fact]
    public void A_building_drawn_on_the_hillside_stands_level_on_its_lot()
    {
        var bare = Load();
        var g = bare.Map.Geology!;
        double Fall(CellCoord at) => Ground(at).Max(c => g.HeightM(c)) - Ground(at).Min(c => g.HeightM(c));
        var slope = bare.Map.Cells.Select(c => c.Coord)
            .Where(c => Ground(c).All(p => bare.Map.TryGetCell(p, out var cell) && bare.Map.IsBuildable(cell) && !g.IsTerrace(p)) && Fall(c) > 0.5)
            .OrderByDescending(Fall).First(c => SiteError(bare, c) is null && Accepts(c));

        var world = Load(root => root["Workplaces"]!.AsArray().Add(Workplace(1, slope, DrawnPlanTests.Shop)));

        var drawn = Assert.Single(world.Buildings, b => b.Shape?.Plan is not null);
        Assert.Equal(slope, drawn.Position);
        var corners = ReliefEndpoints.Corners(world, g);
        var under = Ground(slope).SelectMany(c => Enumerable.Range(0, 4).Select(k => corners[(c.Y + k / 2) * (g.Width + 1) + c.X + k % 2])).Distinct().ToList();
        float level = Assert.Single(under); // um piso só: nem vão nem parede enterrada
        Assert.Equal(Ground(slope).Average(c => g.HeightM(c)), level, 0.01);
        Assert.True(Fall(slope) > 0.5, $"o chão de antes caía {Fall(slope):F2} m sob a planta");
    }

    [Fact]
    public void A_plan_on_a_slope_too_steep_to_build_is_refused_with_the_reason()
    {
        var bare = Load();
        var steep = bare.Map.Cells.First(c => Ground(c.Coord).All(p => bare.Map.TryGetCell(p, out var cell) && !cell.HasWater && !bare.Map.IsBuildable(cell))).Coord;

        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(root => root["Workplaces"]!.AsArray().Add(Workplace(1, steep, DrawnPlanTests.Shop))));

        Assert.False(loaded.IsSuccess);
        Assert.Contains("Workplaces[].Plan: a encosta é íngreme demais em (", loaded.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_plan_never_covers_a_mine_nor_leans_on_it()
    {
        var world = Load();
        var free = world.Map.Cells.Select(c => c.Coord).First(c => SiteError(world, c) is null);
        var ledger = world.MineBook();
        ledger.Add(ledger.Open(MountainVillage.MineOf(world).Id.Value), new MineCut { X = free.X - 1, Y = free.Y, Shaft = true });

        Assert.Contains("a mina ou a gruta está em (", SiteError(world, free), StringComparison.Ordinal);
    }

    /// <summary>"Produz o mesmo que…" a mina: a receita vai inteira, com o <c>Mine</c>, e o lugar fica junto do veio, com ou sem planta desenhada.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_own_type_copied_from_the_mine_digs_like_it(bool drawn)
    {
        var asked = MountainVillage.MineOf(Load()).Location;
        var world = Load(root =>
        {
            if (root["LocationTypeIds"] is JsonArray { Count: > 0 } ids) ids.Add(OwnMine);
            root["Recipes"]![OwnMine.ToString()] = root["Recipes"]![MountainVillage.MineType.ToString()]!.DeepClone();
            root["Furnishings"]![OwnMine.ToString()] = new JsonArray("bench");
            root["Workplaces"]!.AsArray().Add(Workplace(OwnMine, asked, drawn ? DrawnPlanTests.Shop : null));
        });

        var recipe = world.EconomyCatalog.Recipes[OwnMine];
        Assert.NotNull(recipe.Mine);
        Assert.Equal(MountainVillage.RecipeOf(world).Mine, recipe.Mine);

        var place = world.Workplaces.Single(w => w.LocationType.Id == OwnMine);
        var building = world.FindBuilding(place.Building!.Value)!;
        Assert.Equal(drawn, building.Shape?.Plan is not null);
        Assert.Equal(building.Position, place.Location);
        long ore = 0;
        for (int turn = 0; turn < 60 && ore == 0; turn++)
            ore += MineWorks.Work(world, place, recipe, world.EconomyRules, 6).GetValueOrDefault(MountainVillage.Ore);
        Assert.True(ore > 0, $"a mina em {place.Location} não tirou minério");
    }

    [Fact]
    public void A_bad_mine_block_is_refused_with_its_field_in_the_scenario_and_in_a_building_type()
    {
        var bad = JsonNode.Parse("""{"Inputs":{},"Outputs":{"6":2},"MaxWorkersPerCycle":2,"Mine":{"ReachM":0}}""")!.AsObject();
        Assert.StartsWith("Recipes[100].Mine.ReachM: fora de", EconomyScenarioLoader.LoadRecipe("Recipes[100]", bad).Error, StringComparison.Ordinal);
        bad["Mine"] = JsonNode.Parse("""{"Reach":10}""");
        Assert.StartsWith("Recipe.Mine", EconomyScenarioLoader.LoadRecipe("Recipe", bad).Error, StringComparison.Ordinal);
    }

    /// <summary>Relevo, carga (#179), cultura (#115) e planta desenhada no mesmo mundo: salvo e reaberto, ele segue igual.</summary>
    [Fact]
    public void A_mountain_world_with_a_drawn_building_reopens_and_goes_on_the_same()
    {
        var bare = Load();
        var free = bare.Map.Cells.Select(c => c.Coord).First(c => !bare.Map.Geology!.IsTerrace(c) && SiteError(bare, c) is null && Accepts(c));
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(root =>
        {
            root["Invention"] = JsonNode.Parse("""{"Cargo":{},"Haul":{}}""");
            root["CultureValues"] = new JsonObject();
            root["Workplaces"]!.AsArray().Add(Workplace(1, free, DrawnPlanTests.Shop));
        }));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        Assert.NotNull(world.Cultures);
        clock.Run(world, 24 * 3 + 9);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        var plan = Assert.Single(reopened.Buildings, b => b.Shape?.Plan is not null).Shape!.Value.Plan!;
        Assert.Equal(DrawnPlanRules.CountsOf(Shop(), world.ObjectCatalog), DrawnPlanRules.CountsOf(plan, reopened.ObjectCatalog));
        Assert.Equal(ReliefEndpoints.Corners(world, world.Map.Geology!), ReliefEndpoints.Corners(reopened, reopened.Map.Geology!));

        clock.Run(world, 24);
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick).Run(reopened, 24);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
