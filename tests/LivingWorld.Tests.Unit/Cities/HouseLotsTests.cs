using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#251 (AD-368): no mundo que o jogador cria pelo menu, cada família nasce na casa dela, num lote do traçado, com quarto, cozinha e
/// sala do tamanho de jogar; a família que sobra abre lote novo em vez de morar no andar de cima de outra. Sem o dado, a regra de antes
/// (um domicílio por andar).</summary>
public class HouseLotsTests
{
    [Theory]
    [InlineData("vila-pequena", 7UL)]
    [InlineData("vila-pequena", 42UL)]
    [InlineData("cidade-media", 11UL)]
    [InlineData("grande-metropole", 99UL)]
    public void Every_family_of_a_menu_world_is_born_in_its_own_house_on_a_street_lot_with_playable_rooms(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        var stats = HouseLotStats.Measure(world);
        Assert.Equal(1, stats.MaxHouseholdsPerHouse); // antes: duas famílias por casa, uma em cada andar
        Assert.Equal(stats.Households, stats.Houses); // uma casa por família, nenhuma vazia
        Assert.Equal(0, stats.Homeless);
        Assert.Equal(stats.Houses, stats.PlayableHouses); // quarto, cozinha e sala de 2 × 2 células ou mais no térreo
        var layout = CityLayoutStats.Measure(world);
        Assert.Equal(0, layout.Overlapping);
        Assert.Equal(0, layout.DoorsBlocked);
        // as portas dão para a rua do traçado: antes só a primeira casa achava lote na rua (o alcance era o de uma vila vazia) e até
        // 1 prédio em 4 ficava sem rua; agora no máximo 1 em 7 (o resto é o terreno: água, encosta, fim do traçado)
        Assert.True(layout.DoorsOffStreet * 7 <= layout.Buildings, $"{period} {seed}: {layout.DoorsOffStreet} de {layout.Buildings} portas longe da rua");
    }

    [Fact]
    public void The_family_house_rule_is_data_and_without_it_a_house_holds_one_household_per_floor()
    {
        var (plain, _) = ScenarioRunner.Create(3);
        var house = plain.Buildings.First(b => CityOccupancy.IsDwelling(plain, b.BuildingTypeId) && b.Position is not null);
        Assert.Equal(0, DwellingCapacity.FamiliesPerHouse(plain));
        Assert.Equal(DwellingCapacity.FloorsOf(house), DwellingCapacity.Of(plain, house)); // o mundo de hoje
        Assert.Equal(DwellingCapacity.FloorsOf(house), DwellingCapacity.CrowdUnits(plain, house));

        var (family, _) = MenuWorlds.Load("vila-pequena", 7);
        var home = family.Buildings.First(b => CityOccupancy.IsDwelling(family, b.BuildingTypeId) && b.Position is not null);
        Assert.True(DwellingCapacity.FloorsOf(home) > 1, "a casa do menu é sobrado");
        Assert.Equal(1, DwellingCapacity.Of(family, home)); // de uma família só, com os dois andares
        Assert.Equal(DwellingCapacity.FloorsOf(home), DwellingCapacity.CrowdUnits(family, home)); // o aperto segue sendo gente por andar
        // o resto do traçado é o da vila de código: do dado vêm só a regra da casa, o alcance dos lotes pela gente (o dobro de casas, a mesma área por casa)
        // e a ferraria que incomoda (#195), que as duas vilas declaram igual
        var expected = ScenarioRunner.DefaultCityLayout with { Sizes = BuildingSizeRules.Default with { HouseholdsPerHouse = 1, ChainCellsPerSqrtPerson = LivingWorld.Api.Periods.DefaultPeriodSeeder.FamilyHouseChain } };
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(expected), System.Text.Json.JsonSerializer.Serialize(family.CityRules.EffectiveLayout()));
    }

    /// <summary>Num térreo de 6 × 4 células com sala, cozinha e quarto, o corte pela área deixava a cozinha numa faixa de 4 × 1 (1,5 m de largura,
    /// onde a mesa ocupa a passagem). Com <c>minSide: 2</c> no dado, cada cômodo cabe um quadrado de 3 × 3 m; sem ele, o corte de antes.</summary>
    [Fact]
    public void A_room_with_a_minimum_side_is_never_cut_into_a_strip_and_without_it_the_cut_is_the_old_one()
    {
        var floor = new List<CellCoord>();
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 6; x++) floor.Add(new CellCoord(x, y));
        var entry = new CellCoord(0, 2);
        RoomKind Kind(string id, double weight, int side) => new(id, [], weight, 4, side);
        int strips = 0;
        foreach (long seed in new long[] { 1, 7, 42, 99, 275, 5, 11, 123 })
        {
            var wide = RoomPlanner.Plan(floor, entry, [Kind("sala", 3, 2), Kind("cozinha", 2, 2), Kind("quarto", 2, 2)], BuildingMaterial.WoodWall, seed);
            Assert.Equal(3, wide.Rooms.Count);
            Assert.All(wide.Rooms, r => Assert.True(RoomPlanner.Fits(r.Cells, 2), $"semente {seed}: {r.Kind} sem 3 × 3 m"));
            var old = RoomPlanner.Plan(floor, entry, [Kind("sala", 3, 1), Kind("cozinha", 2, 1), Kind("quarto", 2, 1)], BuildingMaterial.WoodWall, seed);
            Assert.Equal(3, old.Rooms.Count);
            if (old.Rooms.Any(r => !RoomPlanner.Fits(r.Cells, 2))) strips++; // a faixa que o lado mínimo evita
        }

        Assert.True(strips > 0, "sem o lado mínimo, o corte pela área deixa uma faixa em parte das sementes");
    }

    /// <summary>O cliente testa a casa do menu com a planta que o motor manda (<c>client/godot/tests/fixtures/menu_family_house.json</c>, o
    /// interior da casa da primeira família de <c>vila-pequena</c>, semente 7, sem os ocupantes): se a planta mudar, a foto do cliente
    /// também tem de mudar. <c>LW_WRITE_CLIENT_FIXTURE=1</c> regrava.</summary>
    [Fact]
    public void The_client_fixture_is_the_interior_the_engine_sends_for_a_menu_family_house()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var home = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).First();
        var snapshot = ClientFixture(world, home.Dwelling!.Value, "menu_family_house");
        Assert.Equal(2, snapshot.Layout.Floors);
        Assert.Equal(["sala", "cozinha", "quarto"], snapshot.Rooms![0].Rooms.Select(r => r.Kind).OrderBy(k => k switch { "sala" => 0, "cozinha" => 1, _ => 2 }));
    }

    /// <summary>#1147/#517: e as casas do menu em que uma peça do térreo subiu para o andar vazio, uma de três andares e uma pequena: a câmera de dentro do cliente é medida nelas.
    /// Na vila pequena, a primeira a partir da semente 7 em que isso acontece: com o pátio de lenha (#189) é em 7 de 60, e a de semente 7 deixou de ser uma delas.</summary>
    [Theory]
    [InlineData("altos-do-varal", "upstairs_house_altos", 3)]
    [InlineData("vila-pequena", "upstairs_house_vila", 2)]
    public void The_client_fixture_of_the_house_with_a_piece_sent_upstairs_is_what_the_engine_sends(string scenario, string fixture, int floors)
    {
        var worlds = scenario == "vila-pequena" ? Enumerable.Range(7, 60).Select(seed => MenuWorlds.Load(scenario, (ulong)seed).World) : [CityOnly(scenario, 7)];
        var (world, home) = worlds.Select(w => (World: w, Home: Sent(w))).First(h => h.Home is not null);
        Assert.Equal(floors, ClientFixture(world, home!.Id, fixture).Layout.Floors);
    }

    /// <summary>A primeira casa com uma peça que não coube no térreo.</summary>
    private static Building? Sent(LivingWorld.Simulation.Core.WorldState world)
    {
        var catalog = world.ObjectCatalog!;
        return world.Buildings.OrderBy(b => b.Id.Value)
            .FirstOrDefault(b => HomeFurniture.Of(b, catalog).Take(catalog.FurnishingFor(b.BuildingTypeId).Count).Any(p => p.Spot is { Floor: > 0 }));
    }

    /// <summary>O mundo de período sem os pacotes dele: só a cidade.</summary>
    private static LivingWorld.Simulation.Core.WorldState CityOnly(string period, ulong seed)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "periods", period + ".json")))!.AsObject();
        root.Remove("Packs");
        SandboxFixtures.WithoutNewShops(root); // a casa gravada é a do mundo sem a loja de roupa e o bar (#1534, #1281)
        root["Seed"] = seed;
        return ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
    }

    private static LivingWorld.Api.Visual.Projection.InteriorSnapshot ClientFixture(LivingWorld.Simulation.Core.WorldState world, LivingWorld.Domain.Shared.BuildingId building, string name)
    {
        var snapshot = LivingWorld.Api.Visual.Projection.InteriorProjector.Build(world, building).Value!;
        var node = System.Text.Json.JsonSerializer.SerializeToNode(snapshot with { Occupants = [] }, LivingWorld.Api.Realtime.VisualWire.Options)!.AsObject();
        string json = node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";
        string path = Path.Combine(RepoRoot(), "client", "godot", "tests", "fixtures", name + ".json");
        if (Environment.GetEnvironmentVariable("LW_WRITE_CLIENT_FIXTURE") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }
        Assert.Equal(json, File.ReadAllText(path).ReplaceLineEndings("\n"));
        return snapshot;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }

    [Fact]
    public void A_second_family_in_a_family_house_needs_its_own_and_the_first_one_stays()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var families = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).ToList();
        var owner = families[0];
        var guest = families[1];
        guest.MoveIn(owner.Dwelling!.Value, owner.Location); // a segunda família foi morar na casa da primeira
        var tenants = DwellingCapacity.TenantsByBuilding(world);
        var host = new Dictionary<LivingWorld.Domain.Shared.BuildingId, long> { [owner.Dwelling!.Value] = owner.Id.Value };
        Assert.False(BuildWorks.NeedsHouse(world, owner, tenants, host)); // a dona fica
        Assert.True(BuildWorks.NeedsHouse(world, guest, tenants, host)); // a outra abre lote (obra) ou muda para uma vazia
    }

    /// <summary>O mundo gravado antes do <c>minSide</c> (sem o campo no JSON) volta igual: o padrão fica fora do JSON, então a reabertura
    /// reconstrói o hash canônico gravado (com padrão 1 escrito, o jogo salvo antes da #251 não abria: "não reconstrói o hash").</summary>
    [Fact]
    public void A_world_saved_before_min_side_reloads_to_the_same_canonical_json()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Simulation.Core.WorldSnapshot.Serialize(world))!;
        Assert.True(StripMinSide(saved) > 0); // o mundo do menu tem cômodo com lado mínimo

        var reloaded = System.Text.Json.Nodes.JsonNode.Parse(
            LivingWorld.Simulation.Core.WorldSnapshot.Serialize(LivingWorld.Simulation.Core.WorldSnapshot.Deserialize(saved.ToJsonString())));

        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(saved, reloaded));
    }

    private static int StripMinSide(System.Text.Json.Nodes.JsonNode? node)
    {
        int removed = 0;
        if (node is System.Text.Json.Nodes.JsonObject o)
        {
            if (o.Remove("MinSide")) removed++;
            foreach (var (_, child) in o.ToList()) removed += StripMinSide(child);
        }
        else if (node is System.Text.Json.Nodes.JsonArray a)
            foreach (var child in a) removed += StripMinSide(child);
        return removed;
    }
}
