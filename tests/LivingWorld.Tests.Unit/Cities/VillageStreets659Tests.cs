using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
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
    [InlineData("vila-pequena", 1UL)] // a menor do menu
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

    /// <summary>Um mundo salvo pelo código de antes da AD-421 (arquivo gravado por ele, 5 dias de vila-pequena e 12 casas sem posição gravada, as
    /// derivadas de quando falta terra) abre com cada prédio no mesmo lugar, com a mesma porta e o mesmo quintal que aquele código dava.</summary>
    [Fact]
    public void A_world_saved_before_these_rules_reopens_with_the_same_lots_and_doors()
    {
        string file = Path.Combine(SandboxFixtures.RepoRoot(), "tests", "fixtures", "saves", "vila-pequena-antes-da-ad421");
        using var reader = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(file + ".json.gz"), System.IO.Compression.CompressionMode.Decompress));
        string saved = reader.ReadToEnd();
        Assert.DoesNotContain("RowGapCells", saved, StringComparison.Ordinal); // é mesmo o formato antigo
        var world = WorldSnapshot.Deserialize(saved);
        Assert.Equal(12, world.Buildings.Count(b => b.Position is null));

        Assert.Equal(File.ReadAllLines(file + ".lotes.txt"), Lots(world));
        Assert.Equal(0, StreetLayoutStats.Measure(world).Unreachable);
    }

    /// <summary>A vila que cresce depois da semeadura segue a mesma regra: a casa nova da fila de obra deixa rua e quintal.</summary>
    [Fact]
    public void Houses_added_later_keep_the_street_and_the_yard()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242UL);
        Assert.Equal(0, StreetLayoutStats.Measure(world).RowGaps);
        for (int i = 0; i < 12; i++) Assert.True(AddHouse(world), $"casa nova {i + 1} sem lote");
        var plan = StreetLayoutStats.Measure(world);
        Assert.True(plan.RowGaps == 0 && plan.NarrowFronts == 0 && plan.SquareOpen == plan.SquareCells && plan.Unreachable == 0, plan.Line("depois de 12 casas"));
    }

    /// <summary>A caixa de areia (24 × 24 células) é pequena para o vão de 2: a regra cede antes de a casa nova ficar sem lote.</summary>
    [Fact]
    public void The_small_sandbox_still_has_a_lot_for_a_new_house()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 275UL;
        var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        Assert.Equal((24, 24, 2), (world.Map.Width, world.Map.Height, world.CityRules.EffectiveLayout().RowGapCells));
        var before = StreetLayoutStats.Measure(world);
        Assert.True(AddHouse(world), before.Line("sandbox sem lote"));
        var plan = StreetLayoutStats.Measure(world);
        Assert.True(plan.Unreachable == 0 && plan.SquareOpen == before.SquareOpen, plan.Line("sandbox"));
        Assert.Equal(0, CityLayoutStats.Measure(world).Overlapping);
    }

    /// <summary>Num mapa apertado o largo encolhe antes de tirar a terra das casas: 100 pessoas em 24 × 24 células com a planta padrão têm as mesmas
    /// 11 casas de antes da AD-421 (com o largo de 11 células eram 8, e mais famílias em cada uma).</summary>
    [Fact]
    public void On_a_tight_map_the_square_shrinks_before_the_houses_run_out_of_land()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "modern.json")))!;
        root["Width"] = 24;
        root["Height"] = 24;
        var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var plan = StreetLayoutStats.Measure(world);
        Assert.True(plan.Dwellings >= 11 && plan.SquareOpen == plan.SquareCells && plan.Unreachable == 0, plan.Line("24 x 24"));
    }

    /// <summary>O largo que encolhe não muda nenhum mundo do jogo: com e sem o limite, as ruas e os lotes são os mesmos.</summary>
    [Theory]
    [InlineData("default.json", 1UL)]
    [InlineData("periods/medieval.json", 1UL)]
    [InlineData("sandbox-casal", 275UL)]
    [InlineData("vila-pequena", 1UL)]
    [InlineData("cidade-media", 4242UL)]
    [InlineData("grande-metropole", 3UL)]
    public void The_square_limit_changes_no_world_of_the_game(string source, ulong seed)
    {
        string payload = source.EndsWith(".json", StringComparison.Ordinal)
            ? File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", source))
            : LivingWorld.Api.Periods.DefaultPeriodSeeder.DataPayloadFor(source) ?? LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(source);
        (string[] Lots, List<CellCoord> Streets) Plan(double? share)
        {
            var root = JsonNode.Parse(payload)!;
            root["Seed"] = seed;
            if (share is { } s) root["CityLayout"]!["SquareMapShare"] = s;
            var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
            return (Lots(world), [.. world.ActiveCities().SelectMany(c => CityStreets.Of(world, c).Cells)]);
        }
        var with = Plan(null);
        var without = Plan(0);
        Assert.NotEmpty(with.Lots);
        Assert.Equal(without.Lots, with.Lots);
        Assert.Equal(without.Streets, with.Streets);
    }

    /// <summary>A casa pronta da fila da cidade, pelo caminho de <see cref="ConstructionSystem"/>; falso se só coubesse sobre rua ou água.</summary>
    private static bool AddHouse(WorldState world)
    {
        var city = world.ActiveCities().First();
        int type = world.Buildings.First(b => b.City == city.Id && CityOccupancy.IsDwelling(world, b.BuildingTypeId)).BuildingTypeId;
        var shape = BuildingSizes.For(world, new BuildingId(world.NextBuildingId), type);
        var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, type, 0, shape: shape);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        if (BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true) is not { } found) return false;
        var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, type, 0, found.Lot.Position, found.Lot.Orientation,
            croftCells: found.Lot.Croft, shape: found.Shape);
        var streets = CityStreets.Of(world, city);
        world.AddBuilding(building);
        return !BuildingFootprintGenerator.Generate(building).Any(c =>
        {
            var at = new CellCoord(c.Cell.X + found.Lot.Position.X, c.Cell.Y + found.Lot.Position.Y);
            return streets.Contains(at) || (world.Map.TryGetCell(at, out var cell) && cell.HasWater);
        });
    }

    private static string[] Lots(WorldState world) =>
        [.. world.ActiveCities().SelectMany(city => CityStreets.Placed(world, city)).Select(p =>
        {
            var door = LivingWorld.Simulation.Cities.Layout.LotGeometry.DoorOf(BuildingFootprintGenerator.Generate(p.Building)).Door;
            return $"{p.Building.Id.Value} {p.Origin.X},{p.Origin.Y} porta {door.X},{door.Y} quintal {p.Croft}";
        })];
}
