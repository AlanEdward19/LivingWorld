using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Packs;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#659 (AD-421): a planta do mundo do menu é rua, quintal e largo, não fileiras com becos de 1,5 m. Sem as poças (#637) o
/// planejador adensava a terra seca: o fundo de uma fileira ficava a 1 célula da frente da outra, as vielas tinham 1 célula e a forja do
/// miolo cobria o largo. O vão vem do dado (<c>RowGapCells</c>, <c>LaneWidthCells</c>), igual em todo mundo e período, e não da água.</summary>
public class VillageStreets659Tests
{
    /// <summary>#860: em todo cenário, traga ele <c>CityLayout</c> ou não, o mundo novo grava a planta com que nasceu. Reaberto, dá o mesmo hash e deixa
    /// cada prédio no lugar, também a casa sem posição gravada (a derivada de quando falta terra).</summary>
    [Fact]
    public void Every_new_world_saves_its_layout_and_reopens_with_every_building_in_place()
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var files = Directory.GetFiles(Path.Combine(scenarios, "periods"), "*.json").Concat(Directory.GetFiles(scenarios, "*.json")).Order(StringComparer.Ordinal).ToList();
        Assert.True(files.Count(f => !File.ReadAllText(f).Contains("\"CityLayout\"")) >= 7, "faltam cenários sem CityLayout");
        var worlds = new List<(string Name, WorldState World)>();
        foreach (string file in files)
        {
            var loaded = ScenarioLoaderV2.LoadWorld(PeriodPacks.Split(File.ReadAllText(file)).Value.Json); // com os pacotes, o teste seguinte
            Assert.True(loaded.IsSuccess, $"{Path.GetFileName(file)}: {loaded.Error}");
            worlds.Add((Path.GetFileName(file), loaded.Value.World));
        }
        worlds.Add(("vila de código", ScenarioRunner.Create(1).World));
        foreach (var (name, world) in worlds) ReopensWithItsLayout(name, world);
    }

    /// <summary>#860: o mundo criado com pacotes também: os de herói sobre a vila deles e, num cenário sem <c>CityLayout</c>, um pacote que não fala da planta
    /// (nasce com a padrão) e um que traz a sua (nasce com a do pacote).</summary>
    [Fact]
    public void A_new_world_with_packs_saves_its_layout_too()
    {
        int hero = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods"), "*.json").Order(StringComparer.Ordinal))
        {
            var (json, ids) = PeriodPacks.Split(File.ReadAllText(file)).Value;
            if (ids.Count == 0) continue;
            var world = PackFixtures.World(json, [.. ids.Select(HeroPacksTests.Read)]).World;
            Assert.Equal(ids.Count, world.Packs?.Count);
            ReopensWithItsLayout(Path.GetFileName(file), world);
            hero++;
        }
        Assert.True(hero >= 4, $"só {hero} períodos com pacote");

        string modern = PackFixtures.Read("periods", "modern.json");
        var silent = PackFixtures.World(modern, PackFixtures.Pack("brilho", """{"Presentation":{"effects":[{"id":"brilho","kind":"aura","colors":["ffcc00"]}]}}""")).World;
        ReopensWithItsLayout("modern com pacote sem planta", silent);
        Assert.Equal(CityLayoutRules.Default, silent.CityRules.Layout);
        var own = PackFixtures.World(modern, PackFixtures.Pack("ruas", """{"CityLayout":{"MaxStreetCells":41}}""")).World;
        ReopensWithItsLayout("modern com a planta do pacote", own);
        Assert.Equal(41, own.CityRules.Layout!.MaxStreetCells);
    }

    /// <summary>O mundo gravou a planta e, reaberto, dá o mesmo hash, a mesma planta e cada prédio no lugar, também três casas sem posição gravada.</summary>
    private static void ReopensWithItsLayout(string name, WorldState world)
    {
        Assert.True(world.CityRules.Layout is not null, $"{name}: planta não gravada");
        if (world.ActiveCities().FirstOrDefault() is { } city && world.Buildings.FirstOrDefault(b => b.City == city.Id) is { } house)
            for (int i = 0; i < 3; i++) world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, house.BuildingTypeId, 0, shape: house.Shape));
        var reopened = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.Write(world, null).Block);
        Assert.True(WorldSnapshot.CanonicalHash(world) == WorldSnapshot.CanonicalHash(reopened), $"{name}: hash");
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(world.CityRules.Layout), System.Text.Json.JsonSerializer.Serialize(reopened.CityRules.Layout));
        Assert.Equal(StreetLayoutStats.LotLines(world), StreetLayoutStats.LotLines(reopened));
    }

    /// <summary>#860: a planta de quem foi salvo sem ela não acompanha o padrão de hoje. Falhou aqui? Um padrão mudou: escreva o valor de antes em
    /// <see cref="CityLayoutRules.Unsaved"/>, não neste texto.</summary>
    [Fact]
    public void The_layout_of_a_world_saved_without_one_is_frozen() =>
        Assert.Equal("""{"Enabled":true,"SquareRadiusCells":3,"MaxStreetCells":60,"LaneSpacingCells":22,"CentralDepthCells":5,"FrontYardCells":1,"SideSetbackCells":1,"FarmerCroftCells":3,"ArtisanCroftCells":2,"LargeFamilyMembers":5,"PoorMeansFraction":0.5,"RichMeansFactor":2,"CroftValuePerCell":0.02,"TrodResidents":12,"CroftDetourCells":4,"PathCells":8,"ChainedBoundsReachCells":6,"Sizes":{"TimberSpanMeters":6,"StoneSpanMeters":7.5,"HouseBaseLengthMeters":7.5,"LengthPerOccupantMeters":1.2,"HouseMaxLengthMeters":12,"BayMeters":3,"WorkshopSpanMeters":7.5,"WorkshopLengthMeters":9,"BarnSpanMeters":9,"BarnLengthMeters":12,"BarnMaxLengthMeters":18,"WorkersPerBay":20,"CityRingCells":8,"ChainCellsPerSqrtPerson":2.5},"StreetWidthCells":3,"Streets":{"CrowdPersonsPerFloor":5,"SqualorCrowdWeight":0.3,"SqualorCloseWeight":0.3,"SqualorDrainWeight":0.2,"SqualorWaterWeight":0.2,"SqualorWaterFarHours":2,"SourceCrowdHouses":8,"SourceCrowdRadius":3,"QuarterHygiene":true,"HygieneGain":2,"HygieneReference":0.12,"HygieneFloor":0.6,"HygieneMax":2.5,"WallContagion":true,"WallContactsPerDay":2,"RegardLocal":0.4,"RegardOutsider":-0.2,"RegardTraitWeight":0.25,"RegardHabit":0.8,"RegardPerCrime":0.25,"RegardCrimeMax":0.75,"DenseSqualor":0.35,"QuarterInLotChoice":true,"QuarterDaysPerYear":20,"QuarterInValue":true,"QuarterValuePenalty":0.4,"QuarterInMigration":true,"AmbientStepsByHour":true,"AmbientStepsPerHour":0.3333333333333333,"AnchorLoneHouse":true,"CityHoldsItsBuildings":true,"CutAtNeighbourCity":true,"RecordAuthoredLots":true,"NetEntryBestPair":true,"ObstacleOnCompletion":true,"LotsAvoidTrodden":true,"PrototypeHaulsMaterial":true,"Enabled":true,"TrailWear":150,"DirtWear":1500,"WearRetainPm":850,"ReviewMonths":3,"TrailPm":850,"DirtPm":800,"GravelPm":750,"StonePm":700,"DetourPm":830,"OverPm":1500,"HaulerOffRoadCells":2,"PavingDirtCells":12,"PavingPrototypeTicks":720,"StoneSkillAxis":4,"GravelHoursPerCell":40,"StoneHoursPerCell":120,"LoadsPerCell":4,"StoneTerrainId":3,"StoneResourceId":5,"StoneUnitsPerCell":4,"CrewMax":6,"CrewHoursPerDay":8,"PaybackYears":10,"MaxCellsPerWork":8,"GravelDecayPm":8,"StoneDecayPm":3,"PassesPerDecayPoint":200,"RepairBelowPm":600,"FoundingCommuteHours":2,"SiteOfferMax":30,"SiteJoinMin":3,"SiteReserveDays":30,"CarryPmPerKg":5,"CarryMaxKg":40,"SiteLoadKg":25,"HistoryRounds":2,"HistoryMarketTripsPerMonth":4,"BuildNeedsCrew":true,"HouseIsWork":true,"VentureIsWork":true,"HelpersBuild":true,"WageBidding":true,"HouseHours":480,"HouseGatherHours":160,"HouseMaterialResourceId":3,"HouseMaterialUnits":20,"MaterialOnSite":true,"WorkDayEvents":true,"HaulersWalk":true,"MaterialFromHome":true,"CutWithoutWalk":true,"BuyPartialLoads":true,"MutiraoDays":true,"MutiraoDayMin":0.4,"OwnHomeDaysPerYear":30,"LotChoices":8,"WaterTripsPerMemberDay":0.25,"MarketTripsPerMemberDay":0.15,"CroftHoursPerCell":6,"CroftFeeDaysPerCell":2,"BuildDaylightEndHour":20,"HelperNeedFloor":40,"HelpersMax":6,"MutiraoAffection":50,"HelpMin":0.25,"OfferRaisePm":100,"OfferMaxPm":3000,"QuitMargin":1.25,"SiteComfortReserves":10,"QuitMarginSlack":1.1,"QuitMarginPeak":1000000000,"StallDays":7,"PrototypeIsWork":true,"PrototypeHours":120,"LodgeWithParents":true,"LodgersSharePot":true,"LodgersShareTable":true,"NeolocalCouples":true,"SiteStaleMonths":6,"BuildUnitsPerLoad":2,"NearestJob":true,"AfterWorkOutings":true,"OutingFromHour":6,"OutingUntilHour":20,"OutingBlockHours":6,"OutingStayWithCompany":0.5,"OutingStrollMinCells":3,"OutingStrollMaxCells":8,"OutingHomewardHour":19,"SightOuting":{"AloneGiveUpMin":20,"EmptyMemoryHours":168,"EmptyHourSpan":2,"EmptyFactor":0.15,"WorthMin":0},"SightAtOutingDestination":true,"CompanyLeavingWakes":true}}""", System.Text.Json.JsonSerializer.Serialize(CityLayoutRules.Unsaved));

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

    /// <summary>O mundo gravado antes destes campos volta igual: eles seguem fora do JSON, senão a reabertura não reconstrói o hash canônico
    /// gravado e o jogo salvo não abre (o mundo salvo de verdade pelo código de antes está em <c>SavedBeforeStreets659Tests</c>).</summary>
    [Fact]
    public void A_world_saved_before_these_fields_reloads_to_the_same_canonical_json()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var saved = LivingWorld.Tests.Shared.Snapshot.WholeLayoutSave.Of(world);
        var layout = saved["CityRules"]!["Layout"]!.AsObject();
        foreach (string field in new[] { "LaneWidthCells", "RowGapCells", "SquareMapShare" }) Assert.True(layout.Remove(field), field);

        var old = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(old))));
        var rules = old.CityRules.EffectiveLayout();
        Assert.Equal((1, 0, 5), (rules.EffectiveLaneWidth(), rules.EffectiveRowGap(), rules.SquareRadiusOn(20, 20)));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)))); // o novo também
    }

    /// <summary>#787: o mundo novo com valores fora do padrão grava e reabre os mesmos valores, com o mesmo hash. O zero é um valor: está no JSON e volta
    /// zero, e não nulo (mundo de antes) nem o padrão.</summary>
    [Theory]
    [InlineData(1, 3, 0.1)]
    [InlineData(3, 0, 0.0)]
    public void A_new_world_keeps_its_own_street_values_when_it_reopens(int lane, int rowGap, double squareShare)
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        var fields = root["CityLayout"]!.AsObject();
        fields["LaneWidthCells"] = lane;
        fields["RowGapCells"] = rowGap;
        fields["SquareMapShare"] = squareShare;
        var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;

        var written = JsonNode.Parse(WorldSnapshot.Serialize(world))!["CityRules"]!["LayoutChanges"]!;
        Assert.Equal((lane, rowGap, squareShare), ((int)written["LaneWidthCells"]!, (int)written["RowGapCells"]!, (double)written["SquareMapShare"]!));

        var reopened = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.Write(world, null).Block);
        var rules = reopened.CityRules.EffectiveLayout();
        Assert.Equal<(int?, int?, double?)>((lane, rowGap, squareShare), (rules.LaneWidthCells, rules.RowGapCells, rules.SquareMapShare));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(StreetLayoutStats.LotLines(world), StreetLayoutStats.LotLines(reopened));
    }

    /// <summary>#1025: o mundo novo grava só o que a planta dele muda em relação à congelada, e reabre com a planta com que nasceu. A planta inteira passava de 4 kB por mundo.</summary>
    [Fact]
    public void A_new_world_writes_only_what_its_layout_changes()
    {
        var (world, _) = ScenarioRunner.Create(1);
        var written = JsonNode.Parse(WorldSnapshot.Serialize(world))!["CityRules"]!.AsObject();
        Assert.False(written.ContainsKey("Layout"));
        // um padrão mudou, ou um campo nasceu: aparece aqui, e é o que se quer (o mundo salvo antes não muda). Acrescente à lista; não mexa em layout-reference.json
        Assert.Equal("""{"Streets":{"Places":{"NuisanceByLocationType":{"2":1}}}}""", written["LayoutChanges"]!.ToJsonString());
        ReopensWithItsLayout("vila de código", world);
    }

    /// <summary>#1025: campo aninhado, nulo e zero fora do padrão também voltam iguais; quem não muda nada grava "nada muda", e não a falta da planta.</summary>
    [Fact]
    public void Nested_null_and_zero_changes_come_back()
    {
        var odd = CityLayoutRules.Default with { Sizes = null, SidewalkCells = 2, RowGapCells = 0, Streets = StreetRules.Default with { Wells = null, CrowdPersonsPerFloor = StreetRules.Default.CrowdPersonsPerFloor + 1 } };
        foreach (var layout in new[] { odd, CityLayoutRules.Unsaved, CityLayoutRules.Off })
        {
            var (world, _) = ScenarioRunner.Create(1, cityLayout: layout);
            Assert.NotNull(world.CityRules.LayoutChanges);
            ReopensWithItsLayout(layout.ToString(), world);
        }

        var (same, _) = ScenarioRunner.Create(1, cityLayout: CityLayoutRules.Default);
        Assert.Equal("{}", JsonNode.Parse(WorldSnapshot.Serialize(same))!["CityRules"]!["LayoutChanges"]!.ToJsonString());
    }

    /// <summary>#1025: a referência não muda. Falhou aqui? Desfaça a edição de <c>layout-reference.json</c>: todo mundo salvo depois da #1025 lê a planta por ela.</summary>
    [Fact]
    public void The_layout_reference_is_frozen()
    {
        using var stream = typeof(CityLayoutRules).Assembly.GetManifestResourceStream("city.layout-reference.json")!;
        string text = JsonNode.Parse(stream)!.ToJsonString();
        Assert.Equal("5379b5b0597d8ff4b0f214b89e728984615a8fe72e4231f1908778aa82e30664", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
    }

    /// <summary>#1025: o mundo salvo com a planta inteira segue gravado inteiro: abre e regrava com o mesmo hash.</summary>
    [Fact]
    public void A_world_saved_with_its_whole_layout_keeps_its_hash()
    {
        var saved = LivingWorld.Tests.Shared.Snapshot.WholeLayoutSave.Of(MenuWorlds.Load("vila-pequena", 1).World);
        var old = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(old))));
        Assert.Equal(WorldSnapshot.CanonicalHash(old), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old))));
        Assert.False(old.CityRules.LayoutAsChanges);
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
        Assert.Equal((24, 24, 2), (world.Map.Width, world.Map.Height, world.CityRules.EffectiveLayout().EffectiveRowGap()));
        var before = StreetLayoutStats.Measure(world);
        Assert.True(AddHouse(world), before.Line("sandbox sem lote"));
        var plan = StreetLayoutStats.Measure(world);
        Assert.True(plan.Unreachable == 0 && plan.SquareOpen == before.SquareOpen, plan.Line("sandbox"));
        Assert.Equal(0, CityLayoutStats.Measure(world).Overlapping);
    }

    /// <summary>Num mapa apertado o largo encolhe antes de tirar a terra das casas: 100 pessoas em 20 e 22 células de lado, com três sementes, moram
    /// em pelo menos as 45 casas de antes da AD-421 (com o largo inteiro de 11 células são 40).</summary>
    [Fact]
    public void On_a_tight_map_the_square_shrinks_before_the_houses_run_out_of_land()
    {
        string modern = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "modern.json"));
        int Homes(double share)
        {
            int homes = 0;
            foreach (int size in new[] { 20, 22 })
                foreach (ulong seed in new[] { 1UL, 2UL, 3UL })
                {
                    var root = JsonNode.Parse(modern)!;
                    (root["Width"], root["Height"], root["Seed"]) = (size, size, seed);
                    root["CityLayout"] = new JsonObject { ["SquareMapShare"] = share };
                    var (world, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
                    homes += world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).Select(h => h.Dwelling!.Value).Distinct().Count();
                }
            return homes;
        }
        int shrunk = Homes(CityLayoutRules.Default.SquareMapShare!.Value), whole = Homes(0);
        Assert.True(shrunk >= 45 && shrunk > whole, $"casas com o largo que encolhe {shrunk}, com o largo inteiro {whole}");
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
            return (StreetLayoutStats.LotLines(world), [.. world.ActiveCities().SelectMany(c => CityStreets.Of(world, c).Cells)]);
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
}
