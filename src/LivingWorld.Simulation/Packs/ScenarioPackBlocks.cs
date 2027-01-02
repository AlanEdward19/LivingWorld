using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Ontogeny;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Wildlife;

namespace LivingWorld.Simulation.Packs;

/// <summary>#106 (ADR-0070): os blocos que o cenário já lê, cada um com o validador do próprio cenário. O que fica de fora está em
/// <see cref="NotForPacks"/>, com o motivo; um teste confere que toda chave dos cenários está num lado ou no outro.</summary>
public static class ScenarioPackBlocks
{
    /// <summary>Chaves da raiz do cenário que um pacote não mexe.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotForPacks = Reasons(
        ("é a escolha de quem cria o mundo (mapa, lugares e pessoas)",
            "Seed Width Height RegionSize Relief Cells Settlements VillageX VillageY InitialPopulation Culture Cities Buildings Portals Workplaces "
            + "CapacityByResourceLocation AuthoredHouseholds CareerStart Owners Tenancies Rentals StartHour"),
        ("saiu com a tecnologia por eixos (#175): use Paving", "Emergence"),
        ("é o período que escolhe os pacotes; um pacote não liga outro (use requires)", PeriodPacks.Key),
        ("é encanamento do arquivo de cenário", "CatalogExtends objectsFormat BillUses ObjectUses Epoch"),
        ("são os nomes e as origens do catálogo do jogo; o poder do pacote já entra nele com Name e Source (#1368)", "PowerCatalog"),
        ("são os modelos de veículo que o jogo já traz; o do pacote entra em Home.haul.vehicles e vence pelo id (#1426)", "VehicleCatalog"),
        ("é a regra do domínio do poder, a mesma em todo mundo (#1444)", "PowerMastery"),
        ("são os pedidos entre moradores e as palavras da história, os mesmos em todo mundo (#1444)", "Favors LifeStory"),
        ("são o nome e o modelo das peças básicas da casa, de um arquivo do jogo; a peça do pacote já traz os dela (#1451)", "looks"),
        ("são os jogos de cores das casas que o jogo já traz; os do pacote entram em Presentation.houseStyles (#1505)", "sets"),
        ("são as falas de base da conversa; o pacote traz as dele dentro de Social, em dialogue (#455)", "dialogue"),
        ("é limite de desempenho do motor", "MaxAliveNpcs MaxBytesPerNpcPerYear MaxActionSelectionSteps MaterializationIdleTicksBeforeEligible"));

    public static IEnumerable<IPackBlock> All =>
    [
        .. Group(MapScenarioLoader.Load, "TerrainIds[] BiomeIds[] ResourceIds[] CostWeights", readsMap: true),
        .. Group(PopulationScenarioLoader.Load, "ProfessionIds[] CultureIds[] LocationTypeIds[] LifeTableBrackets[] MaxLongevityYears# FertilityMinAge# FertilityMaxAge# "
            + "AnnualConceptionChance# GestationDays# ConditionalInitialMortality? Reproduction TradeMinAgeYears#"),
        .. Group(BehaviorScenarioLoader.Load, "HungerDecayPerHour# ThirstDecayPerHour# SleepDecayPerHour# SocialDecayPerHour# UrgencyThreshold# HysteresisEnabled? "
            + "ContinuityBonus# HomelessSleepEfficiency# StarvationSurvivalHours# SeekCompanyMaxCells# MealTimeDeficit# SleepRecoverPerHour# SleepHungerFactor# SleepThirstFactor# "
            + "SleepNightHours[] RestPlaces MaxDurationHours Rhythm DefaultAction= RoutineSlots[] SelfCare NeedCatalog Aspirations"),
        .. Group(EconomyScenarioLoader.Load, "EconomyEnabled? FoodResourceId# WaterResourceId# PriceSensitivity# SpoilagePerDayByResource WageByProfession PriceFloor "
            + "PriceCeiling DemandBaselinePerNpc WageTaxRate# SurplusDrawShare# PresenceNeedsWork? InitialPantryPerMember# InitialWalletPerNpc# Venture Credit Circulation DayLabour InitialCoin Reactive Tenure Recipes "
            + "MarketLocationTypeIds[] CraftLocationTypeIds[] LocationTypeByProfession"),
        .. Group(json => CityScenarioLoader.Load(json), "CitiesEnabled? FoodShortageThreshold# HousingShortageThreshold# SecurityShortageThreshold# EmigrationRatePerDeficitUnit# "
            + "MigrationEmploymentWeight# MigrationFoodWeight# MigrationSecurityWeight# MigrationFamilyTiesWeight# FoundingConcentrationThreshold# "
            + "FoundingResourceThreshold# FoundingRouteThreshold# FoundingDefensibilityThreshold# FoundingLeadershipThreshold# OrganizationTicks# "
            + "AbsorptionRingCells# MigrationOpeningWaitDays# CityLayout BuildingRecipes"),
        .. Group(PeriodDynamicsLoader.Load, "Dynamics"),
        .. Group(PeriodDescriptorsLoader.Load, "Descriptors"),
        .. Group(ResourceProcessCatalogLoader.Load, "Resources[] ProcessRecipes[]"),
        .. Group(ExtraordinaryScenarioLoader.Load, "Extraordinary", readsItself: true),
        new ScenarioPackBlock(PowerMakerPack.Key, Shapes(PowerMakerPack.Key), root => MakerParts(root[PowerMakerPack.Key])), // #1440
        .. Group(PavingScenarioLoader.Load, "Paving"),
        .. Group(json => PavingScenarioLoader.Load(json) is { IsSuccess: true, Value: { } paving } ? KnownTechnologies.Load(json, paving) // #183
            : Result<IReadOnlyList<(string, LivingWorld.Domain.Emergence.TechnologyVector)>>.Fail(PavingScenarioLoader.Load(json).Error!), "Known[]"),
        .. Group(OntogenyScenarioLoader.Load, "Ontogeny"),
        .. Group(WorldRulesScenarioLoader.LoadDisease, "Disease"),
        .. Group(WorldRulesScenarioLoader.LoadClimate, "Climate"),
        .. Group(WorldRulesScenarioLoader.LoadTheft, "Theft"),
        .. Group(WorldRulesScenarioLoader.LoadCrime, "Crime"),
        .. Group(WorldRulesScenarioLoader.LoadFire, "Fire"), // #210: causa nova de incêndio soma por Id
        .. Group(WorldRulesScenarioLoader.LoadEmergencies, "Emergencies"), // #1369: linha aérea nova soma por Id
        .. Group(WorldRulesScenarioLoader.LoadNeighborhoods, "Neighborhoods"), // #1367
        .. Group(WorldRulesScenarioLoader.LoadTransit, "Transit"), // #1367: linha de ônibus nova soma por Id
        .. Group(Organizations.OrganizationScenarioBlock.Read, Organizations.OrganizationScenarioBlock.BlockName), // #1504: tipo de grupo novo soma por Id; grupo já formado entra no fim
        .. Group(WorldRulesScenarioLoader.LoadPress, "Press"), // #1566: jornal novo soma por Id
        .. Group(WorldRulesScenarioLoader.LoadRailways, "Railways"), // #1505: linha de trem nova soma por Id
        .. Group(json => EconomyScenarioLoader.Load(json) is { IsSuccess: true, Value: { } economy } ? WildlifeScenarioLoader.Load(json, economy) // #1427: bicho e planta por pacote
            : Result<WildlifeScenario?>.Fail(EconomyScenarioLoader.Load(json).Error!), "Wildlife"),
        .. Group(EmergentTradesBlock.Load, EmergentTradesBlock.Key),
        .. Group(NamingBlocks.LoadNames, NamingBlocks.Names),
        .. Group(NamingBlocks.LoadNovelty, NamingBlocks.Novelty),
        .. Group(NamingBlocks.LoadLineages, NamingBlocks.Lineages),
        .. Group(PeriodDefinitionValidator.Validate, ScenarioRules.BlockId), // #162: qualquer regra do mundo, conferida por cima do cenário inteiro
        .. Group(json => NamingScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "Naming"),
        .. Group(json => MarriageScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "Marriage"),
        .. Group(json => HouseholdCareScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "HouseholdCare"),
        .. Group(json => KinScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "Kin"),
        .. Group(json => SmallChildScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "SmallChild"),
        .. Group(json => EngagementScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "Engagement"),
        .. Group(json => AppearanceScenarioLoader.Load(JsonNode.Parse(json)!.AsObject()), "Appearance"),
        .. Group(json => ObjectCatalogScenarioLoader.Load(JsonNode.Parse(json)!.AsObject()), "Objects[] Furnishings FurnishingSwaps HomesBySize[] FurnishingsLeftOut FamilyBeds Rooms Needs[] NeedStartJitter "
            + "NeedStartCurve NeedCritical AutoLight DayPlan Symptoms Clothes Social Moods Careers Home Spoilage Shopping Illness Faith Pregnancy Wear Repair Making Phone"),
        new ScenarioPackBlock("Players", Shapes("Players"), root => Players(root["Players"])),
        .. Group(json => PeriodCustoms.Load(JsonNode.Parse(json)!, ScenarioRunner.DefaultFamilyRules), "Family Unions CropYear"), // #183
        .. Names("Brain NaturalWater").Select(id => new ScenarioPackBlock(id, Shapes(id), root => Toggle(root, id))),
        new ScenarioPackBlock("Invention", Shapes("Invention"), root => InventionScenarioReader.ReadStrict(root["Invention"],
            WorldRulesScenarioLoader.LoadDisease(root.ToJsonString()).Value ?? LivingWorld.Domain.Health.DiseaseRules.Disabled)),
    ];

    // no texto das listas acima: "[]" = lista, "?" = sim ou não, "=" = texto, "#" = número, nada = objeto
    private static IPackBlock Block(string mark, Func<JsonObject, Result<object?>> read, bool readsMap = false, bool readsItself = false)
    {
        var kind = mark[^1] switch { ']' => PackValue.List, '?' => PackValue.Boolean, '=' => PackValue.Text, '#' => PackValue.Number, _ => PackValue.Object };
        var id = mark.TrimEnd('[', ']', '?', '=', '#');
        return new ScenarioPackBlock(id, Shapes(id) with { Kind = kind }, read, readsMap, readsItself);
    }

    private static PackShape Shapes(string id) => id switch
    {
        "TerrainIds" or "BiomeIds" or "ResourceIds" or "ProfessionIds" or "CultureIds" or "LocationTypeIds" or "MarketLocationTypeIds" or "CraftLocationTypeIds" =>
            new PackShape(Sets: [id]),
        "Dynamics" => new PackShape(
            Keys: Map(("Dynamics.ProfessionBiases", "ProfessionId"), ("Dynamics.SkillBiases", "SkillId")),
            Append: ["Dynamics.TransformationRules"]),
        "Rhythm" => new PackShape(Keys: Map(("Rhythm.Calendar.Days", "Id"), ("Rhythm.Calendar.Customs", "Kind")), Append: ["Rhythm.Shifts"]), // o primeiro turno que serve vence: o acréscimo nunca muda o de um ofício que já tinha
        "NeedCatalog" => new PackShape(Keys: Map(("NeedCatalog.Needs", "Id"))), // #147
        "Aspirations" => new PackShape(Keys: Map(("Aspirations.Types", "Id"))), // #148
        "Resources" => new PackShape(Keys: Map(("Resources", "Id")), Replaceable: false),
        "ProcessRecipes" => new PackShape(Append: ["ProcessRecipes"], Replaceable: false),
        "Extraordinary" => new PackShape(Keys: Map(("Extraordinary.Origins.Exposures", "Type"), ("Extraordinary.Origins.Weaknesses", "Type")),
            Append: ["Extraordinary.CulturalResponses", "Extraordinary.Origins.Biology", "Extraordinary.Origins.Training"]),
        PowerMakerPack.Key => new PackShape(Sets: ["PowerMaker.Sources"]),
        "Fire" => new PackShape(Keys: Map(("Fire.Igniting", "Type"))),
        "Wildlife" => new PackShape(Keys: Map(("Wildlife.Species", "Species"), ("Wildlife.Life", "Species"), ("Wildlife.Plants", "Id")), Append: ["Wildlife.Looks"]),
        "Organizations" => new PackShape(Keys: Map(("Organizations.Types", "Id")), Append: ["Organizations.Founded"]),
        "Players" => new PackShape(AnyCase: true),
        "Naming" => new PackShape(Keys: Map(("Naming.Cultures", "Culture"))),
        "Marriage" => new PackShape(Keys: Map(("Marriage.Cultures", "Culture"))),
        "Objects" => new PackShape(Defaults: new Dictionary<string, int> { ["objectsFormat"] = LivingWorld.Domain.Objects.ObjectCatalog.CurrentFormat }),
        "Recipes" or "BuildingRecipes" => new PackShape(Atomic: [$"{id}.*"]),
        "Furnishings" => new PackShape(Append: ["Furnishings.*"], Replaceable: false),
        "Wear" or "Repair" => new PackShape(Keys: Map(($"{id}.items", "object"))),
        "Spoilage" or "Shopping" => new PackShape(Keys: Map(("Spoilage.items", "resource"), ("Shopping.supply", "resource"))),
        _ => PackShape.Default,
    };

    private static IEnumerable<IPackBlock> Group<T>(Func<string, Result<T>> load, string ids, bool readsMap = false, bool readsItself = false) =>
        Names(ids).Select(id => Block(id, root =>
        {
            var loaded = load(root.ToJsonString());
            return loaded.IsSuccess ? Result<object?>.Ok(new[] { loaded.Value }) : Result<object?>.Fail(loaded.Error!);
        }, readsMap, readsItself));

    /// <summary>Os cartões e matérias do criador de poderes: nenhum sistema do mundo os lê, só a tela que monta o poder.</summary>
    private static Result<object?> MakerParts(JsonNode? block)
    {
        var read = PowerMakerPack.Add(PowerMaker.Embedded, block);
        return read.IsSuccess ? Result<object?>.Ok(read.Value.Seen) : Result<object?>.Fail(read.Error!);
    }

    /// <summary>Os blocos que só ligam ou desligam uma regra: o motor lê <c>Enabled</c> e mais nada.</summary>
    private static Result<object?> Toggle(JsonObject root, string id)
    {
        var block = root[id] as JsonObject;
        if (block?.FirstOrDefault(p => p.Key != "Enabled").Key is { } other) return Result<object?>.Fail($"{id}.{other}: campo desconhecido (só aceita Enabled)");
        return block?["Enabled"] is JsonValue v && v.TryGetValue(out bool _) ? Result<object?>.Ok(null) : Result<object?>.Fail($"{id}.Enabled: true ou false");
    }

    internal static readonly JsonSerializerOptions PlayersStrict = new(ScenarioLoaderV2.PlayersJson) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private static Result<object?> Players(JsonNode? node)
    {
        try
        {
            if (node.Deserialize<PlayerRules>(PlayersStrict) is not { } rules) return Result<object?>.Fail("Players: bloco inválido");
            return (rules.Impact?.Validate() ?? rules.Fast?.Validate(rules.Impact is not null)) is { } wrong ? Result<object?>.Fail(wrong) : Result<object?>.Ok(null);
        }
        catch (JsonException e)
        {
            return Result<object?>.Fail($"Players: {e.Message}");
        }
    }

    private static string[] Names(string list) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, string> Map(params (string Path, string Key)[] pairs) => pairs.ToDictionary(p => p.Path, p => p.Key);

    private static Dictionary<string, string> Reasons(params (string Why, string Ids)[] groups) =>
        groups.SelectMany(g => Names(g.Ids).Select(id => (id, g.Why))).ToDictionary(p => p.id, p => p.Why);

    private sealed class ScenarioPackBlock(string id, PackShape shape, Func<JsonObject, Result<object?>> read, bool readsMap = false, bool readsItself = false) : IPackBlock
    {
        public string Id => id;

        public PackShape Shape => shape;

        public bool ReadsMap => readsMap;

        public bool ReadsItself => readsItself;

        public Result<Unit> Validate(JsonObject scenario) => read(scenario) is { IsSuccess: false } wrong ? Result<Unit>.Fail(wrong.Error!) : Result<Unit>.Ok(Unit.Value);

        public object? Read(JsonObject scenario) => read(scenario).Value;
    }
}
