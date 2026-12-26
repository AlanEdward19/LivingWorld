using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Creator;

/// <summary>#46: a planta que o jogador desenha vira prédio de verdade (cômodos, leitos, vagas e pontos de uso), e a que não serve é recusada pelo nome.</summary>
public class DrawnPlanTests
{
    /// <summary>Dois andares de 6 × 5: três camas, uma mesa e um banco.</summary>
    internal const string House = """
        {"Floors":[
          {"Rows":["aaabbb","aaabbb","aaabbb","aaabbb","aaabbb"],"Rooms":{"a":"sala","b":"quarto"},"Doors":[[2,2,3,2]]},
          {"Rows":["cccddd","cccddd","cccddd","cccddd","cccddd"],"Rooms":{"c":"quarto"},"Doors":[[2,2,3,2]]}],
         "Door":[1,4],"Stair":[5,0],
         "Furniture":[{"Id":"table","Floor":0,"X":0,"Y":0},{"Id":"bench","Floor":0,"X":0,"Y":2,"Facing":90},{"Id":"bed","Floor":0,"X":5,"Y":4},
           {"Id":"bed","Floor":1,"X":0,"Y":0},{"Id":"bed","Floor":1,"X":0,"Y":4,"Facing":90}]}
        """;

    /// <summary>Uma loja térrea de 5 × 4 com três postos de trabalho e um banco.</summary>
    internal const string Shop = """
        {"Floors":[{"Rows":["aaaaa","aaaaa","aaaaa","aaaaa"],"Rooms":{"a":"oficina"}}],"Door":[2,3],
         "Furniture":[{"Id":"counter","Floor":0,"X":0,"Y":0},{"Id":"counter","Floor":0,"X":4,"Y":0},{"Id":"anvil","Floor":0,"X":2,"Y":0},{"Id":"bench","Floor":0,"X":0,"Y":2}]}
        """;

    private static readonly string Village = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "test-living-village.json"));

    private static JsonObject Workplace(string? plan, int x = 28, int y = 28, int? vacancies = null, int orientation = 0)
    {
        var item = new JsonObject
        {
            ["LocationTypeId"] = 2,
            ["X"] = x,
            ["Y"] = y,
            ["Treasury"] = 1000,
            ["Stock"] = new JsonObject(),
            ["Prices"] = new JsonObject { ["4"] = 5 },
            ["Orientation"] = orientation,
        };
        if (vacancies is { } v) item["MaxVacancies"] = v;
        if (plan is not null) item["Plan"] = JsonNode.Parse(plan);
        return JsonNode.Parse(item.ToJsonString())!.AsObject(); // como chega pela rota
    }

    private static JsonObject Family(string plan)
    {
        var family = JsonNode.Parse("""{"Members":[{"Name":"Ana","Sex":"Female","AgeYears":30,"ProfessionId":1,"Spouse":1},{"Name":"Beto","Sex":"Male","AgeYears":32,"ProfessionId":2,"Spouse":0}]}""")!.AsObject();
        family["Plan"] = JsonNode.Parse(plan);
        return family;
    }

    private static string Scenario(Action<JsonObject>? edit = null)
    {
        var root = JsonNode.Parse(Village)!.AsObject();
        DefaultObjects.AddTo(root); // o catálogo que todo mundo criado pelo menu tem
        edit?.Invoke(root);
        return root.ToJsonString();
    }

    private static WorldState Load(Action<JsonObject>? edit = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(edit));
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static string RefusalOf(Action<JsonObject> edit)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(edit));
        Assert.False(loaded.IsSuccess);
        return loaded.Error!;
    }

    private static string? ErrorOf(string plan) => DrawnPlanRules.Read(JsonNode.Parse(plan), "Plan") is { IsSuccess: false } bad ? bad.Error : null;

    private static string Edited(string plan, Action<JsonObject> edit)
    {
        var node = JsonNode.Parse(plan)!.AsObject();
        edit(node);
        return node.ToJsonString();
    }

    // ---------------- planta válida ----------------

    [Fact]
    public void A_drawn_house_gives_the_family_its_rooms_beds_and_use_points()
    {
        var world = Load(root => root["AuthoredHouseholds"] = new JsonArray(Family(House)));

        var home = Assert.Single(world.Buildings, b => b.Shape?.Plan is not null);
        Assert.Contains(world.Households, h => h.Dwelling == home.Id);
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        Assert.Equal(["table", "bench", "bed", "bed", "bed"], pieces.Select(p => p.Id));
        Assert.All(pieces, p => Assert.NotNull(p.Spot));
        Assert.Equal(3, HomeFurniture.BedSpots(home, world.ObjectCatalog!).Count);
        Assert.Equal((3, 0, 5), DrawnPlanRules.CountsOf(home.Shape!.Value.Plan!, world.ObjectCatalog));

        var layout = BuildingLayoutGenerator.Generate(home);
        Assert.Equal(2, layout.FloorLayouts.Count);
        Assert.All(layout.FloorLayouts, f => Assert.Equal(30, f.Cells.Count));
        var floors = BuildingRooms.Of(home, world.ObjectCatalog).Floors;
        Assert.Equal(["sala", "quarto"], floors[0].Rooms.Select(r => r.Kind)); // o da porta primeiro
        Assert.Equal([null, "quarto"], floors[1].Rooms.Select(r => r.Kind).OrderBy(k => k, StringComparer.Ordinal));
    }

    /// <summary>O mundo do menu dá cama à gente da casa e mobília ao andar de cima pelo tipo (#516); a casa desenhada já diz tudo, e fica como foi desenhada.</summary>
    [Fact]
    public void A_drawn_house_does_not_get_the_beds_and_upper_furniture_of_its_type()
    {
        var world = Load(root =>
        {
            root["AuthoredHouseholds"] = new JsonArray(Family(House));
            foreach (var bed in root["Objects"]!.AsArray().Where(o => (string?)o!["id"] == "bed"))
                bed!["uses"] = JsonNode.Parse("""[{"id":"sleep","name":"Dormir","action":1,"durationMin":480,"effects":[]}]""");
            root["FamilyBeds"] = JsonNode.Parse("""{"-1":{"object":"bed","max":4}}""");
            root["Furnishings"]!["-1@up"] = new JsonArray("bench");
        });
        var catalog = world.ObjectCatalog!;
        Assert.NotNull(catalog.FamilyBedsFor(-1));
        Assert.Single(catalog.UpperFurnishingFor(-1));

        var home = Assert.Single(world.Buildings, b => b.Shape?.Plan is not null);
        Assert.Equal(-1, home.BuildingTypeId);
        home.FamilyBeds = 4;
        Assert.Equal(["table", "bench", "bed", "bed", "bed"], HomeFurniture.Of(home, catalog).Select(p => p.Id));
        Assert.Equal(5, HomeFurniture.BaseCount(home, catalog));

        // #894: cada morador na sua vez entre as camas desenhadas, e não no chão por falta de uma cama do tipo
        var family = world.Households.Single(h => h.Dwelling == home.Id);
        Assert.Equal(Enumerable.Range(0, family.Members.Count).Select(i => (int?)i),
            family.Members.OrderBy(m => m.Value).Select(m => BuildingOccupancySystem.SleeperRank(world, world.FindNpc(m)!, home, groundOnly: false)));
        // e a segunda família que se muda para lá não entra na conta de camas do tipo
        var guests = world.Households.First(h => h.Dwelling is not null && h.Dwelling != home.Id && !h.IsEmpty);
        world.MoveHousehold(guests, home.Id, home.Position!.Value);
        Assert.Null(guests.JoinedHomeAtTick);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void The_plan_turns_whole_with_the_lot(int orientation)
    {
        var plan = DrawnPlanRules.Read(JsonNode.Parse(House), "Plan").Value!;
        var catalog = Load().ObjectCatalog!;
        var layout = BuildingLayoutGenerator.Generate(new(7), 2, orientation, plan.Shape);
        var ground = layout.FloorLayouts[0].Cells.ToDictionary(c => c.Cell, c => c.Material);

        Assert.Equal(BuildingMaterial.Door, ground[plan.Turn(plan.Door, orientation)]);
        Assert.Equal(BuildingMaterial.Stair, ground[plan.Turn(plan.Stair!.Value, orientation)]);
        for (int level = 0; level < 2; level++)
        {
            var rooms = plan.RoomsAt(level, orientation, BuildingMaterial.WoodWall);
            Assert.Equal(2, rooms.Rooms.Count);
            Assert.Equal(layout.FloorLayouts[level].Cells.Select(c => c.Cell).ToHashSet(), rooms.Rooms.SelectMany(r => r.Cells).ToHashSet());
            Assert.Single(rooms.Doors);
            Assert.Equal(4, rooms.Walls.Count); // cinco arestas entre os dois cômodos, uma delas é a porta
        }

        // o móvel gira junto: a frente dele continua virada para a mesma parede do desenho
        var building = new Building(new(7), default, 2, 0, new CellCoord(3, 3), orientation, shape: plan.Shape);
        var bench = HomeFurniture.Of(building, catalog)[1].Spot!.Value;
        Assert.Equal(plan.Turn(new CellCoord(0, 2), orientation), bench.Cell);
        var front = FurnitureFront(bench.Facing);
        var drawnFront = FurnitureFront(90);
        var expected = plan.Turn(new CellCoord(0 + drawnFront.X, 2 + drawnFront.Y), orientation);
        Assert.Equal(expected, new CellCoord(bench.Cell.X + front.X, bench.Cell.Y + front.Y));
    }

    private static CellCoord FurnitureFront(int facing)
    {
        var (x, y) = LivingWorld.Domain.Objects.ObjectFootprint.Back(facing);
        return new CellCoord(-x, -y);
    }

    [Fact]
    public void A_drawn_shop_opens_as_many_jobs_as_it_has_work_posts()
    {
        var world = Load(root => root["Workplaces"]!.AsArray().Add(Workplace(Shop)));

        var shop = Assert.Single(world.Workplaces, w => world.FindBuilding(w.Building!.Value)!.Shape?.Plan is not null);
        Assert.Equal(3, shop.MaxVacancies);
        Assert.Equal(new CellCoord(28, 28), shop.Location);
        Assert.Equal((0, 3, 4), DrawnPlanRules.CountsOf(world.FindBuilding(shop.Building!.Value)!.Shape!.Value.Plan!, world.ObjectCatalog));

        var fewer = Load(root => root["Workplaces"]!.AsArray().Add(Workplace(Shop, vacancies: 2)));
        Assert.Contains(fewer.Workplaces, w => w.Location == new CellCoord(28, 28) && w.MaxVacancies == 2);
        Assert.Contains("a planta só tem 3 postos", RefusalOf(root => root["Workplaces"]!.AsArray().Add(Workplace(Shop, vacancies: 4))));
    }

    [Fact]
    public void The_same_plans_open_the_same_world_and_the_saved_world_keeps_them()
    {
        static void Edit(JsonObject root)
        {
            root["AuthoredHouseholds"] = new JsonArray(Family(House));
            root["Workplaces"]!.AsArray().Add(Workplace(Shop, orientation: 90));
        }

        var (a, b) = (Load(Edit), Load(Edit));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(a.Buildings.Select(x => x.Shape), reopened.Buildings.Select(x => x.Shape));

        var without = Load(root => { Edit(root); root["Workplaces"]![2]!.AsObject()["Plan"]!["Furniture"]![3]!["X"] = 1; });
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(without)); // um móvel uma célula ao lado já é outro mundo
    }

    [Fact]
    public void A_world_without_plans_writes_nothing_about_them() =>
        Assert.DoesNotContain("\"Plan\"", WorldSnapshot.Serialize(Load()));

    [Fact]
    public void The_live_route_builds_the_same_drawn_house_and_shop()
    {
        var world = Load(root => root["InitialPopulation"] = 4);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);

        var home = WorldAuthoringCommands.CreateHousehold(world, ctx, Family(House));
        Assert.True(home.IsSuccess, home.Error);
        var (x, y) = FreeLot(world, Shop);
        var shop = WorldAuthoringCommands.CreateWorkplace(world, ctx, Workplace(Shop, x, y));
        Assert.True(shop.IsSuccess, shop.Error);
        Assert.Equal(2, world.Buildings.Count(b => b.Shape?.Plan is not null));
        Assert.Equal(3, world.Workplaces.Single(w => w.Id.Value == shop.Value!.WorkplaceId).MaxVacancies);
    }

    /// <summary>O primeiro lote onde o desenho cabe: as casas da vila tomam lugares que mudam com a semente.</summary>
    private static (int X, int Y) FreeLot(WorldState world, string plan)
    {
        var drawn = DrawnPlanRules.Read(JsonNode.Parse(plan), "Plan").Value!;
        return Enumerable.Range(0, world.Map.Width * world.Map.Height).Select(i => (X: i % world.Map.Width, Y: i / world.Map.Width))
            .First(c => DrawnPlanRules.SiteError(world, world.Cities[0], drawn, new CellCoord(c.X, c.Y), 0, new(9999)) is null
                && DrawnPlanRules.ReachError(world, world.Cities[0], drawn, new CellCoord(c.X, c.Y), 0, new(9999)) is null);
    }

    // ---------------- recusas, uma regra por vez ----------------

    [Fact]
    public void A_plan_over_another_building_is_refused_with_the_building_named()
    {
        string before = "";
        var world = Load(root => root["Workplaces"]!.AsArray().Add(Workplace(Shop)));
        before = WorldSnapshot.CanonicalHash(world);
        var refused = WorldAuthoringCommands.CreateWorkplace(world, new TickContext(world, world.Rng, world.Scheduler), Workplace(Shop, x: 30, y: 29));

        Assert.False(refused.IsSuccess);
        Assert.Contains("Workplaces[].Plan: colide com o prédio", refused.Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world)); // recusado não deixa rastro
    }

    [Fact]
    public void A_plan_on_water_or_off_the_map_is_refused()
    {
        var world = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "default.json"))).Value.World;
        var wet = world.Map.Cells.Where(c => c.HasWater && c.Coord.X + 5 <= world.Map.Width && c.Coord.Y + 4 <= world.Map.Height).Select(c => c.Coord).First();
        var plan = DrawnPlanRules.Read(JsonNode.Parse(Shop), "Plan").Value!;
        var city = world.Cities[0];

        Assert.Equal($"há água em ({wet.X}, {wet.Y}): ali não se constrói", DrawnPlanRules.SiteError(world, city, plan, wet, 0, new(9999)));
        Assert.Contains("sai do mapa", DrawnPlanRules.SiteError(world, city, plan, new CellCoord(world.Map.Width - 2, 0), 0, new(9999)));
    }

    /// <summary>Longe da vila o motor abria a loja e a cidade não chegava até ela: gente empregada num prédio que ninguém via.</summary>
    [Fact]
    public void A_plan_the_city_does_not_reach_is_refused_when_the_world_is_made_and_in_the_live_world()
    {
        var world = Load();
        var plan = DrawnPlanRules.Read(JsonNode.Parse(Shop), "Plan").Value!;
        var (x, y) = world.Map.Cells.Select(c => c.Coord).First(c => DrawnPlanRules.SiteError(world, world.Cities[0], plan, c, 0, new(9999)) is null
            && DrawnPlanRules.ReachError(world, world.Cities[0], plan, c, 0, new(9999)) is not null); // o chão serve, a vila é que não chega
        string far = $"Workplaces[].Plan: ({x}, {y}) fica longe demais de 'living-village'";
        Assert.Contains(far, RefusalOf(root => root["Workplaces"]!.AsArray().Add(Workplace(Shop, x, y))));

        string before = WorldSnapshot.CanonicalHash(world);
        var live = WorldAuthoringCommands.CreateWorkplace(world, new TickContext(world, world.Rng, world.Scheduler), Workplace(Shop, x, y));
        Assert.Contains(far, live.Error);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world)); // recusado não deixa rastro
    }

    /// <summary>#659 (AD-421): o largo é de todos. O local sem planta sai de lá sozinho; o desenhado é recusado, porque quem desenhou escolheu o lugar.</summary>
    [Theory]
    [InlineData(20, 20)] // o meio da vila
    [InlineData(12, 20)] // só a ponta do prédio entra no largo
    public void A_plan_on_the_square_is_refused(int x, int y)
    {
        string error = RefusalOf(root =>
        {
            root["Workplaces"] = new JsonArray(Workplace(Shop, x, y)); // sem outro prédio por perto: a recusa é da praça
        });

        Assert.True(error.StartsWith("Workplaces[].Plan: cai na praça de 'living-village' em (", StringComparison.Ordinal), error);
    }

    [Fact]
    public void A_door_walled_in_by_a_neighbour_does_not_reach_the_street()
    {
        // a loja de baixo encosta na frente da de cima e cobre a soleira
        string error = RefusalOf(root =>
        {
            root["Workplaces"]!.AsArray().Add(Workplace(Shop, x: 28, y: 32));
            root["Workplaces"]!.AsArray().Add(Workplace(Shop, x: 28, y: 28));
        });

        Assert.True(error.StartsWith("Workplaces[].Plan: a porta não alcança a rua", StringComparison.Ordinal), error);
    }

    [Fact]
    public void A_door_that_does_not_open_to_the_outside_is_refused()
    {
        Assert.Equal("Plan.Door: a porta em (2, 2) não dá para fora do prédio", ErrorOf(Edited(Shop, p => p["Door"] = new JsonArray(2, 2))));
        Assert.Contains("mais de um lado", ErrorOf(Edited(Shop, p => p["Door"] = new JsonArray(0, 3))));
        Assert.Contains("pátio fechado, sem saída para a rua", ErrorOf(
            """{"Floors":[{"Rows":["aaaaa","aaaaa","aa..a","aaaaa","aaaaa"]}],"Door":[2,1]}"""));
    }

    [Fact]
    public void A_loose_stair_is_refused()
    {
        Assert.Equal("Plan.Stair: a planta tem 2 andares e nenhuma escada os liga", ErrorOf(Edited(House, p => p.Remove("Stair"))));
        Assert.Contains("não liga andar nenhum", ErrorOf(Edited(Shop, p => p["Stair"] = new JsonArray(4, 3))));
        Assert.Contains("está solta: ali não há piso", ErrorOf(Edited(House, p => p["Stair"] = new JsonArray(9, 0))));
        Assert.Contains("em cima da porta", ErrorOf(Edited(House, p => p["Stair"] = new JsonArray(1, 4))));
    }

    [Fact]
    public void A_room_without_a_way_out_is_refused()
    {
        Assert.Equal("Plan.Floors[0].Doors: o cômodo em (3, 0) não tem porta que leve à rua", ErrorOf(Edited(House, p => p["Floors"]![0]!.AsObject().Remove("Doors"))));
        Assert.Contains("que leve à escada", ErrorOf(Edited(House, p => p["Floors"]![1]!.AsObject().Remove("Doors"))));
    }

    [Theory]
    [InlineData("""{"Floors":[],"Door":[0,0]}""", "Plan.Floors: precisa de ao menos um andar")]
    [InlineData("""{"Floors":[{"Rows":["aa","aa"]}],"Door":[0,1]}""", "de 3 a 16 células de lado, e esta tem 2 × 2")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aa","aaa"]}],"Door":[1,2]}""", "Plan.Floors[0].Rows: todas as linhas")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"]},{"Rows":["aaa","aaa","aa."]}],"Door":[1,2],"Stair":[0,0]}""", "contorno do térreo")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"],"Rooms":{"z":"sala"}}],"Door":[1,2]}""", "Plan.Floors[0].Rooms.z: não é uma letra desenhada")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"],"Doors":[[0,0,2,0]]}],"Door":[1,2]}""", "Plan.Floors[0].Doors[0]")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"],"Walls":[[-2147483648,0,0,0]]}],"Door":[1,2]}""", "Plan.Floors[0].Walls[0]")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"]}],"Door":[1,2],"Furniture":[{"Id":"bed","Floor":1,"X":0,"Y":0}]}""", "o andar 1 não existe")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa","aaa"]}],"Door":[1,2],"Roof":"flat"}""", "campo desconhecido")]
    [InlineData("""{"Floors":[{"Rows":["aaa","aaa",null]}],"Door":[1,2]}""", "Plan.Floors[0].Rows")]
    [InlineData("7", "campo desconhecido ou de tipo errado")]
    public void A_malformed_drawing_is_refused_by_the_field(string plan, string expected) => Assert.Contains(expected, ErrorOf(plan));

    [Theory]
    [InlineData("Id", "\"trono\"", "Furniture[1].Id: o lugar não tem o móvel 'trono'")]
    [InlineData("X", "0", "já tem um móvel aqui")]
    [InlineData("X", "9", "aqui não é piso da casa")]
    public void Furniture_the_place_cannot_take_is_refused(string field, string value, string expected) => Assert.Contains(expected,
        RefusalOf(root => root["Workplaces"]!.AsArray().Add(Workplace(Edited(Shop, p => p["Furniture"]![1]![field] = JsonNode.Parse(value))))));

    [Fact]
    public void Furniture_that_blocks_the_door_or_a_room_kind_out_of_the_catalog_is_refused()
    {
        Assert.Contains("bloquearia a passagem da porta", RefusalOf(root => root["AuthoredHouseholds"] = new JsonArray(Family(Edited(House, p =>
        {
            p["Furniture"]![1]!["X"] = 2;
            p["Furniture"]![1]!["Y"] = 2;
        })))));
        Assert.Contains("AuthoredHouseholds[0].Plan.Floors[0].Rooms.a: o lugar não tem o cômodo 'cripta'", RefusalOf(root =>
            root["AuthoredHouseholds"] = new JsonArray(Family(Edited(House, p => p["Floors"]![0]!["Rooms"]!["a"] = "cripta")))));
    }

    [Fact]
    public void A_shop_without_work_posts_has_to_say_how_many_jobs_it_opens()
    {
        string bare = Edited(Shop, p => p.Remove("Furniture"));
        Assert.Contains("Workplaces[].MaxVacancies: a planta não tem móvel de trabalho", RefusalOf(root => root["Workplaces"]!.AsArray().Add(Workplace(bare))));
        Assert.Contains(Load(root => root["Workplaces"]!.AsArray().Add(Workplace(bare, vacancies: 5))).Workplaces, w => w.MaxVacancies == 5);
        Assert.Contains("MaxVacancies: campo obrigatório", RefusalOf(root => root["Workplaces"]!.AsArray().Add(Workplace(null))));
        Assert.Contains("NoBuilding: um lugar com planta desenhada tem prédio", RefusalOf(root =>
        {
            var place = Workplace(bare, vacancies: 0);
            place["NoBuilding"] = true;
            root["Workplaces"]!.AsArray().Add(place);
        }));
    }
}
