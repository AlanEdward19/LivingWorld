using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Ontogeny;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Scenarios;

/// <summary>#162: toda regra do mundo pode ser declarada no JSON do cenário (bloco <c>Rules</c>) e dá o mesmo mundo que a regra em código.</summary>
public sealed class ScenarioRulesTests
{
    private static readonly CourtRules CourtRulesInCode = new() { JailDaysMin = 5 };

    private static readonly string Base = Scenario();

    private static string Scenario()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(FindRoot(), "scenarios", "test-civilization.json")))!.AsObject();
        root["InitialPopulation"] = 24;
        root["Cosmos"] = new JsonObject { ["Enabled"] = true };
        root["Players"] = new JsonObject();
        return root.ToJsonString();
    }

    private static string FindRoot() => LivingWorld.Tests.Shared.RepoFolder.Root;

    private static string With(string name, JsonNode value)
    {
        var root = JsonNode.Parse(Base)!.AsObject();
        root["Rules"] = new JsonObject { [name] = value };
        return root.ToJsonString();
    }

    /// <summary>Uma regra em código diferente da do cenário, por regra. Regra nova do mundo sem linha aqui reprova a cobertura.</summary>
    private static readonly IReadOnlyDictionary<string, object> InCode = new Dictionary<string, object>
    {
        ["Population"] = ScenarioRunner.DefaultPopulationRules with { Reproduction = ReproductionRules.Default },
        ["Needs"] = ScenarioRunner.DefaultNeedsRules with { MealDeficit = 40, SleepNightHours = [[0, 0], [50, 6], [100, 9]] },
        ["LifeStage"] = LifeStageRules.Create(12, 60).Value!,
        ["Economy"] = Loaded().EconomyRules with { SurplusDrawShare = 0.5, BoardMaxWageShare = 0.25, Credit = CreditRules.Default, Venture = VentureRules.Default },
        ["Family"] = ScenarioRunner.DefaultFamilyRules with { Unions = UnionRules.Modern, Pressure = PopulationPressureRules.Measured, InfantDeathRisk = 0.01 },
        ["Body"] = BodyRules.Default with { HeightMean = 1.62 },
        ["City"] = Loaded().CityRules with { FoodShortageThreshold = 11, Layout = new() { MaxStreetCells = 41 } },
        ["Perf"] = PerfRules.ScaleSensorInitial,
        ["History"] = HistoryRules.Default with { SkeletonSignificanceThreshold = 0.9 },
        ["AnimalSpecies"] = ScenarioRunner.DefaultAnimalSpeciesRules.Take(1).ToList(),
        ["PlantSpecies"] = ScenarioRunner.DefaultPlantSpeciesRules.Select(p => p with { MaturityStage = 900 }).ToList(),
        ["BiomeSeasonTemperature"] = ScenarioRunner.DefaultBiomeSeasonTemperatureRules.Select(b => b with { BiomeId = 2 }).ToList(),
        ["Disease"] = DiseasePresets.PreIndustrial,
        ["Theft"] = TheftRules.Disabled,
        ["Paving"] = PavingRules.Default with { MinSkill = 33 },
        ["Ontogeny"] = OntogenyDefaults.Human with { FineMotorScalesWork = !OntogenyDefaults.Human.FineMotorScalesWork },
        ["Appearance"] = new AppearanceRules(0.3),
        ["Climate"] = ClimateRules.Default,
        ["Agriculture"] = AgricultureRules.Disabled,
        ["NaturalWater"] = NaturalWaterRules.Disabled,
        ["Combat"] = new CombatRules(3, 40, 0.5),
        ["Brain"] = BrainRules.Ad142,
        ["Cosmos"] = new CosmosRules { UniverseId = "outro" },
        ["Crime"] = CrimeRules.Default with { Court = CourtRulesInCode },
        ["Invention"] = InventionRules.Default with { PantryNeedsPresence = false },
        ["Player"] = new PlayerRules { DeclareDeadAfterDays = 900 },
        ["Presence"] = PresenceRules.Default,
        ["Dearth"] = DearthRules.Default,
        ["Culture"] = new CultureRules { Enabled = true },
        ["Organization"] = new OrganizationRules { Enabled = true },
        ["EmergentTrade"] = new EmergentTradeRules { MinMonths = 24 },
        ["EmergentName"] = new EmergentNameRules { NoWordLossPm = 300 },
        ["Novelty"] = new NoveltyRules { MinDistancePm = 400 },
        ["Lineage"] = new LineageRules { IsolationYears = 30 },
        ["Hearth"] = LivingWorld.Domain.Hearth.HearthRules.Default with { FuelPrice = 3, FibreResourceId = 17, Yard = new() { LocationTypeId = 13, ProfessionId = 13 } },
        ["Wildlife"] = LivingWorld.Domain.Ecology.WildlifeRules.Default with { YoungCatchFactor = 2 },
        ["Fire"] = new LivingWorld.Domain.Fire.FireRules { HelperHarm = 12 },
        ["Press"] = new LivingWorld.Domain.Press.PressRules { Keep = 12, Outlets = [new("folha", "Folha") { Voice = true }] },
        ["Emergency"] = new LivingWorld.Domain.Emergencies.EmergencyRules { HoldupPurse = 12, HelpCells = 30 },
        ["Neighborhoods"] = new LivingWorld.Domain.Cities.NeighborhoodRules { Areas = [new("Vila", 0, 0, 4, 4) { Patrol = 0.5 }] },
        ["Transit"] = new LivingWorld.Domain.Transit.TransitRules { Lines = [new("linha", "Linha", "Centro", 216, "bus") { Price = 7 }] },
        ["Rail"] = new LivingWorld.Domain.Railways.RailRules { Lines = [new("linha", "Linha", [[0.0, 0.0], [50.0, 0.0]], [new("A", [1, 1]), new("B", [49, 1])])] },
        ["Period"] = new List<PeriodTransformationRule> { new(PeriodTransformationKind.Emerge, [], [97], 48) },
    };

    private static WorldState Loaded(string? json = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(json ?? Scenario());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    public static TheoryData<string> Names() => [.. ScenarioRules.Known.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Names))]
    public void A_rule_declared_in_json_gives_the_same_world_as_the_same_rule_in_code(string name)
    {
        Assert.True(InCode.ContainsKey(name), $"{name}Rules: regra do mundo sem linha no teste de paridade");
        var rule = InCode[name];

        string declared = After30Days(ScenarioLoaderV2.LoadWorld(With(name, Json(ScenarioRules.Known[name], rule)!)));
        string inCode = After30Days(ScenarioLoaderV2.LoadWorld(Base, new Dictionary<string, object> { [name] = rule }));

        Assert.Equal(inCode, declared);
        Assert.NotEqual(BaseHash.Value, declared); // a regra chegou mesmo ao mundo
    }

    private static readonly Lazy<string> BaseHash = new(() => After30Days(ScenarioLoaderV2.LoadWorld(Base)));

    private static string After30Days(LivingWorld.Domain.Shared.Result<(WorldState World, LivingWorld.Simulation.Core.WorldClock Clock)> loaded)
    {
        Assert.True(loaded.IsSuccess, loaded.Error);
        loaded.Value.Clock.Run(loaded.Value.World, 30 * 24);
        return WorldSnapshot.CanonicalHash(loaded.Value.World);
    }

    /// <summary>Cada campo de cada regra, sozinho: o leitor o aceita e o valor chega à regra.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Every_field_of_every_rule_can_be_declared(string name)
    {
        var type = ScenarioRules.Known[name];
        var standing = InCode[name];
        if (!RuleReader.IsPart(type)) return; // lista entra inteira: a paridade a cobre
        var stuck = new List<string>();
        foreach (var (path, field, value) in Leaves(type, standing))
        {
            string? error = null;
            if (!Others(value).Any(other => (error = Declare(other)) is null)) stuck.Add($"{name}.{string.Join('.', path)}: {error}");

            string? Declare(JsonNode other)
            {
                JsonNode declared = other.DeepClone();
                foreach (var step in path.Reverse()) declared = new JsonObject { [step] = declared };
                if (RuleReader.Merge(type, standing, declared.AsObject(), name, out var merged) is { } wrong) return wrong;
                object? at = merged;
                foreach (var step in path) at = RuleReader.Fields(at!.GetType())[step].GetValue(at);
                return JsonNode.DeepEquals(other, JsonSerializer.SerializeToNode(at, field.PropertyType, WorldSnapshot.SnapshotJsonOptions)) ? null : "não chegou à regra";
            }
        }

        Assert.True(stuck.Count == 0, string.Join('\n', stuck));
    }

    /// <summary>Outros valores para o campo (vale o primeiro que a regra aceita); coleção entra como está.</summary>
    private static IEnumerable<JsonNode> Others(JsonNode value)
    {
        if (value is not JsonValue v) return [value];
        if (v.TryGetValue(out bool flag)) return [!flag];
        if (v.TryGetValue(out string? text)) return [text + "x", value];
        if (v.TryGetValue(out long whole)) return [whole + 1, whole - 1, whole + 0.01];
        double x = v.GetValue<double>();
        return [x * 0.99, x * 1.01, x + 0.01];
    }

    [Theory]
    [InlineData("""{"Familia":{}}""", "Rules.Familia")]
    [InlineData("""{"Family":[]}""", "Rules.Family")]
    [InlineData("""{"Family":{"Unions":{"Presete":1}}}""", "Rules.Family.Unions.Presete")]
    [InlineData("""{"Family":{"Unions":{"Preset":"Vitoriana"}}}""", "Rules.Family.Unions.Preset")]
    [InlineData("""{"Family":{"InfantDeathRisk":2}}""", "Rules.Family.InfantDeathRisk")]
    [InlineData("""{"Family":{"DecayPerDay":"muito"}}""", "Rules.Family.DecayPerDay")]
    [InlineData("""{"Population":{"GestationDays":0}}""", "Rules.Population.GestationDays")]
    [InlineData("""{"Disease":{"Diseases":[{"Id":1}]}}""", "Rules.Disease.Diseases")]
    [InlineData("""{"Climate":{"Preset":"Default","Weather":{"MeanTempC":[1,2]}}}""", "Rules.Climate.Weather.MeanTempC")]
    [InlineData("""{"Body":{"HeightMin":1}}""", "Rules.Body.HeightMin")]
    [InlineData("""{"Player":{"Possession":{"PursuitMinutesValue":61}}}""", "Rules.Player.Possession.PursuitMinutesValue")]
    [InlineData("""{"Culture":{"Cultures":[{"Id":2,"Values":{"eixo-que-nao-existe":10}}]}}""", "Rules.Culture")]
    [InlineData("""{"Organization":{"Types":[{"Id":"guilda","Succession":"nada"}]}}""", "Rules.Organization")]
    [InlineData("""{"Dearth":{"Kitchen":{"ShareOfRation":3}}}""", "Rules.Dearth.Kitchen.ShareOfRation")]
    [InlineData("""{"History":{"Towns":{"Events":[{"Milestone":"nao-existe","Weight":0.5,"MinPerYear":1,"MinShare":0}]}}}""", "Rules.History.Towns")]
    [InlineData("""{"Player":{"Possession":{"Belief":0.5}}}""", "Rules.Player.Possession.Belief")]
    [InlineData("""{"Player":{"Dead":{"Hours":721}}}""", "Rules.Player.Dead.Hours")]
    [InlineData("""{"Player":{"Fast":{"BlurMps":0}}}""", "Rules.Player.Fast.BlurMps")]
    [InlineData("""{"EmergentTrade":{"MinMonths":0}}""", "Rules.EmergentTrade.MinMonths")]
    [InlineData("""{"EmergentName":{"NoWordLossPm":901}}""", "Rules.EmergentName.NoWordLossPm")]
    [InlineData("""{"Novelty":{"Measure":"Cor"}}""", "Rules.Novelty.Measure")]
    [InlineData("""{"Lineage":{"HotC":-5}}""", "Rules.Lineage.HotC")]
    [InlineData("""{"Hearth":{"FuelResourceId":1,"Yard":{"LocationTypeId":13,"ProfessionId":13}}}""", "Hearth.FuelResourceId")]
    [InlineData("""{"Hearth":{"Yard":{"LocationTypeId":13,"ProfessionId":2}}}""", "Hearth.Yard.ProfessionId")]
    [InlineData("""{"Hearth":{"Yard":{"Lenha":1}}}""", "Rules.Hearth.Yard.Lenha")]
    [InlineData("""{"Wildlife":{"Hunting":{"AccidentFatalShare":2}}}""", "Rules.Wildlife.Hunting.AccidentFatalShare")]
    [InlineData("""{"Wildlife":{},"AnimalSpecies":[]}""", "Wildlife.Species[0].Species")]
    [InlineData("""{"Fire":{"HelperHarm":101}}""", "Rules.Fire.HelperHarm")]
    [InlineData("""{"Agriculture":{"Granary":{"StoreYears":-1}}}""", "Rules.Agriculture.Granary")]
    [InlineData("""{"Period":[{"Kind":"Merge","SourceProfessionIds":[1],"TargetProfessionIds":[2]}]}""", "Rules.Period")]
    [InlineData("""{"Period":[{"Kind":"Disappear","SourceProfessionIds":[99],"TargetProfessionIds":[]}]}""", "Rules.Period")]
    public void A_wrong_rule_fails_naming_the_field(string rules, string field)
    {
        var root = JsonNode.Parse(Base)!.AsObject();
        root["Rules"] = JsonNode.Parse(rules);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void A_rule_turned_off_by_its_own_block_is_not_turned_on_by_the_back_door()
    {
        var root = JsonNode.Parse(With("Invention", new JsonObject { ["PantryNeedsPresence"] = true }))!.AsObject();
        root["Invention"] = new JsonObject { ["Enabled"] = false };
        Assert.Contains("desligada pelo bloco Invention", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>#1340: ofício, nome, novidade e linhagem declarados desligados são a regra ausente, e o bloco próprio desligado não se liga por aqui.</summary>
    [Theory]
    [InlineData("EmergentTrade", "EmergentTrades")]
    [InlineData("EmergentName", "EmergentNames")]
    [InlineData("Novelty", "Novelty")]
    [InlineData("Lineage", "Lineages")]
    [InlineData("Hearth", "Hearth")]
    [InlineData("Wildlife", "Wildlife")]
    [InlineData("Fire", "Fire")]
    public void What_is_born_in_the_world_turns_off_in_either_block(string rule, string block)
    {
        object? Standing(string json) => typeof(WorldState).GetProperty(rule + ScenarioRules.BlockId)!.GetValue(Loaded(json));
        // o lenheiro da casa aquecida precisa de um lugar que este cenário ainda não use
        JsonObject On() => rule == "Hearth" ? new JsonObject { ["Yard"] = new JsonObject { ["LocationTypeId"] = 13, ["ProfessionId"] = 13 } } : [];
        Assert.NotNull(Standing(With(rule, On())));
        Assert.Null(Standing(With(rule, new JsonObject { ["Enabled"] = false })));

        var root = JsonNode.Parse(With(rule, On()))!.AsObject();
        root[block] = new JsonObject { ["Enabled"] = false };
        Assert.Contains($"desligada pelo bloco {block}", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void A_preset_gives_the_whole_rule_and_the_other_fields_go_over_it()
    {
        var world = Loaded(With("Disease", new JsonObject { ["Preset"] = "PreIndustrial", ["CareLevel"] = 0.25, ["_porque"] = "comentário" }));
        Assert.Equal(DiseasePresets.PreIndustrial.Diseases.Count, world.DiseaseRules.Diseases.Count);
        Assert.Equal(0.25, world.DiseaseRules.CareLevel);
        Assert.Equal(UnionRules.Modern, Loaded(With("Family", JsonNode.Parse("""{"Unions":{"Preset":"Modern"}}""")!)).FamilyRules.Unions);
    }

    [Fact]
    public void The_disease_block_reads_the_whole_profile()
    {
        var root = JsonNode.Parse(Base)!.AsObject();
        root["Disease"] = Json(typeof(DiseaseRules), DiseasePresets.PreIndustrial);
        var world = Loaded(root.ToJsonString());
        Assert.Equal(Json(typeof(DiseaseRules), DiseasePresets.PreIndustrial)!.ToJsonString(), Json(typeof(DiseaseRules), world.DiseaseRules)!.ToJsonString());

        root["Disease"]!["Diseases"]![0]!["BedriddenShare"] = 3;
        Assert.Contains("BedriddenShare", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>A regra como o cenário a escreve: só o que se declara (o save também leva valores calculados).</summary>
    private static JsonNode? Json(Type type, object? value)
    {
        if (value is null) return null;
        if (!RuleReader.IsPart(type))
            return JsonSerializer.SerializeToNode(value, type, WorldSnapshot.SnapshotJsonOptions);
        var written = new JsonObject();
        foreach (var field in RuleReader.Fields(type).Values.Distinct())
            written[field.Name] = Json(field.PropertyType, field.GetValue(value));
        return written;
    }

    /// <summary>Cada campo que não é outra regra, com o valor de agora. O nulo (ausente por padrão) fica com a paridade.</summary>
    private static IEnumerable<(string[] Path, PropertyInfo Field, JsonNode Value)> Leaves(Type type, object owner)
    {
        foreach (var field in RuleReader.Fields(type).Values.Distinct().OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (field.GetValue(owner) is not { } value) continue;
            if (!RuleReader.IsPart(field.PropertyType)) yield return ([field.Name], field, JsonSerializer.SerializeToNode(value, field.PropertyType, WorldSnapshot.SnapshotJsonOptions)!);
            else
                foreach (var (path, leaf, inner) in Leaves(field.PropertyType, value)) yield return ([field.Name, .. path], leaf, inner);
        }
    }
}
