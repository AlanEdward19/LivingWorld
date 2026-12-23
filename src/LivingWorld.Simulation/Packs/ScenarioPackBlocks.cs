using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Ontogeny;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Simulation.Packs;

/// <summary>#106 (ADR-0070): os blocos que o cenário já lê, cada um com o validador do próprio cenário. O que fica de fora está em
/// <see cref="NotForPacks"/>, com o motivo; um teste confere que toda chave dos cenários está num lado ou no outro.</summary>
public static class ScenarioPackBlocks
{
    /// <summary>Chaves da raiz do cenário que um pacote não mexe.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotForPacks = Reasons(
        ("é a escolha de quem cria o mundo (mapa, lugares e pessoas)",
            "Seed Width Height RegionSize Cells Settlements VillageX VillageY InitialPopulation Culture Cities Buildings Portals Workplaces "
            + "CapacityByResourceLocation AuthoredHouseholds CareerStart Tenancies StartHour"),
        ("é encanamento do arquivo de cenário", "CatalogExtends objectsFormat BillUses"),
        ("é limite de desempenho do motor", "MaxAliveNpcs MaxBytesPerNpcPerYear MaxActionSelectionSteps MaterializationIdleTicksBeforeEligible"));

    public static IEnumerable<IPackBlock> All =>
    [
        .. Group(MapScenarioLoader.Load, "TerrainIds[] BiomeIds[] ResourceIds[] CostWeights"),
        .. Group(PopulationScenarioLoader.Load, "ProfessionIds[] CultureIds[] LocationTypeIds[] LifeTableBrackets[] MaxLongevityYears# FertilityMinAge# FertilityMaxAge# "
            + "AnnualConceptionChance# GestationDays# ConditionalInitialMortality? Reproduction TradeMinAgeYears#"),
        .. Group(BehaviorScenarioLoader.Load, "HungerDecayPerHour# ThirstDecayPerHour# SleepDecayPerHour# SocialDecayPerHour# UrgencyThreshold# HysteresisEnabled? "
            + "ContinuityBonus# HomelessSleepEfficiency# StarvationSurvivalHours# MealTimeDeficit# SleepRecoverPerHour# SleepHungerFactor# SleepThirstFactor# "
            + "SleepNightHours[] RestPlaces MaxDurationHours Rhythm DefaultAction= RoutineSlots[]"),
        .. Group(EconomyScenarioLoader.Load, "EconomyEnabled? FoodResourceId# WaterResourceId# PriceSensitivity# SpoilagePerDayByResource WageByProfession PriceFloor "
            + "PriceCeiling DemandBaselinePerNpc WageTaxRate# PresenceNeedsWork? InitialPantryPerMember# InitialWalletPerNpc# Venture Credit Recipes "
            + "MarketLocationTypeIds[] CraftLocationTypeIds[] LocationTypeByProfession"),
        .. Group(json => CityScenarioLoader.Load(json), "CitiesEnabled? FoodShortageThreshold# HousingShortageThreshold# SecurityShortageThreshold# EmigrationRatePerDeficitUnit# "
            + "MigrationEmploymentWeight# MigrationFoodWeight# MigrationSecurityWeight# MigrationFamilyTiesWeight# FoundingConcentrationThreshold# "
            + "FoundingResourceThreshold# FoundingRouteThreshold# FoundingDefensibilityThreshold# FoundingLeadershipThreshold# OrganizationTicks# "
            + "AbsorptionRingCells# CityLayout BuildingRecipes"),
        .. Group(PeriodDynamicsLoader.Load, "Dynamics"),
        .. Group(PeriodDescriptorsLoader.Load, "Descriptors"),
        .. Group(ResourceProcessCatalogLoader.Load, "Resources[] ProcessRecipes[]"),
        .. Group(ExtraordinaryScenarioLoader.Load, "Extraordinary"),
        .. Group(EmergenceScenarioLoader.Load, "Emergence"),
        .. Group(OntogenyScenarioLoader.Load, "Ontogeny"),
        .. Group(WorldRulesScenarioLoader.LoadDisease, "Disease"),
        .. Group(WorldRulesScenarioLoader.LoadClimate, "Climate"),
        .. Group(WorldRulesScenarioLoader.LoadTheft, "Theft"),
        .. Group(json => NamingScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules), "Naming"),
        .. Group(json => AppearanceScenarioLoader.Load(JsonNode.Parse(json)!.AsObject()), "Appearance"),
        .. Group(json => ObjectCatalogScenarioLoader.Load(JsonNode.Parse(json)!.AsObject()), "Objects[] Furnishings FurnishingsLeftOut Rooms Needs[] NeedStartJitter "
            + "NeedStartCurve NeedCritical AutoLight DayPlan Symptoms Clothes Social Moods Careers Home Spoilage Shopping Illness Pregnancy Wear Repair"),
        new ScenarioPackBlock("Players", Shapes("Players"), root => Players(root["Players"])),
        .. Names("Invention Crime Brain NaturalWater CropYear").Select(id => new ScenarioPackBlock(id, Shapes(id), root => Toggle(root, id))),
    ];

    // no texto das listas acima: "[]" = lista, "?" = sim ou não, "=" = texto, "#" = número, nada = objeto
    private static IPackBlock Block(string mark, Func<JsonObject, string?> check)
    {
        var kind = mark[^1] switch { ']' => PackValue.List, '?' => PackValue.Boolean, '=' => PackValue.Text, '#' => PackValue.Number, _ => PackValue.Object };
        var id = mark.TrimEnd('[', ']', '?', '=', '#');
        return new ScenarioPackBlock(id, Shapes(id) with { Kind = kind }, check);
    }

    private static PackShape Shapes(string id) => id switch
    {
        "TerrainIds" or "BiomeIds" or "ResourceIds" or "ProfessionIds" or "CultureIds" or "LocationTypeIds" or "MarketLocationTypeIds" or "CraftLocationTypeIds" =>
            new PackShape(Sets: [id]),
        "Dynamics" => new PackShape(
            Keys: Map(("Dynamics.ProfessionBiases", "ProfessionId"), ("Dynamics.SkillBiases", "SkillId")),
            Append: ["Dynamics.TransformationRules"],
            Fields: Only(("Dynamics", "ProfessionBiases SkillBiases TransformationRules"), ("Dynamics.ProfessionBiases[]", "ProfessionId Weight Name NameFemale Outfit"),
                ("Dynamics.SkillBiases[]", "SkillId Weight Name"), ("Dynamics.TransformationRules[]", "Kind SourceProfessionIds TargetProfessionIds TriggerTick"))),
        "Rhythm" => new PackShape(Append: ["Rhythm.Shifts"]), // o primeiro turno que serve vence: o acréscimo nunca muda o de um ofício que já tinha
        "Resources" => new PackShape(Keys: Map(("Resources", "Id")), Replaceable: false, Fields: Only(("Resources[]", "Id Preparation Edible"))),
        "ProcessRecipes" => new PackShape(Append: ["ProcessRecipes"], Replaceable: false,
            Fields: Only(("ProcessRecipes[]", "Kind OutputResourceId OutputQuantity DurationTicks WorkplaceTypeId Inputs"))),
        "Extraordinary" => new PackShape(Append: ["Extraordinary.CulturalResponses"], Fields: Only(
            ("Extraordinary", "Enabled Descriptors Prevalence CulturalResponses Genetics"),
            ("Extraordinary.Descriptors[]", "Id Source Effects Mode Costs Reliability FailureModes IntrinsicVulnerabilities Manifestations AcquisitionRules Appearance "
                + "NeedSubstitution SenescenceRateMultiplier ManifestationCondition Genetics"),
            ("Extraordinary.CulturalResponses[]", "CultureId Manifestation Response"))),
        "Disease" => new PackShape(Fields: Only(("Disease", "Enabled OutbreakPopulationThreshold OutbreakDailyChance Diseases"),
            ("Disease.Diseases[]", "Id ContagionPerContactDay Lethality DurationDays ImmunityDays"))),
        "Climate" => new PackShape(Fields: Only(("Climate", "Enabled MinMilli MaxMilli MeanMilli StdDevMilli Persistence SharedShare Weather"))),
        "Theft" => new PackShape(Fields: Only(("Theft", "Enabled DesperateBelow PersonalityThreshold BaseSuccess DiscoveryChance MaxLootFraction GuardProfessionId GuardEffect"))),
        "Naming" => new PackShape(Keys: Map(("Naming.Cultures", "Culture"))),
        "Objects" => new PackShape(Defaults: new Dictionary<string, int> { ["objectsFormat"] = LivingWorld.Domain.Objects.ObjectCatalog.CurrentFormat }, Fields: Only(
            ("Objects[]", "id name category variationSeed shape usePoints interactions effects resourceId uses rooms light footprint near model"),
            ("Objects[].shape[]", "shape size offset color symmetry"),
            ("Objects[].usePoints[]", "name offset facing action pose"))),
        "Recipes" or "BuildingRecipes" => new PackShape(Atomic: [$"{id}.*"]),
        "Furnishings" => new PackShape(Append: ["Furnishings.*"], Replaceable: false),
        "Wear" or "Repair" => new PackShape(Keys: Map(($"{id}.items", "object"))),
        "Spoilage" or "Shopping" => new PackShape(Keys: Map(("Spoilage.items", "resource"), ("Shopping.supply", "resource"))),
        _ => PackShape.Default,
    };

    private static IEnumerable<IPackBlock> Group<T>(Func<string, Result<T>> load, string ids) =>
        Names(ids).Select(id => Block(id, root =>
        {
            var loaded = load(root.ToJsonString());
            return loaded.IsSuccess ? null : loaded.Error;
        }));

    /// <summary>Os blocos que só ligam ou desligam uma regra: o motor lê <c>Enabled</c> e mais nada.</summary>
    private static string? Toggle(JsonObject root, string id) =>
        root[id] is JsonObject block && block["Enabled"] is JsonValue v && v.TryGetValue(out bool _) && block.Count == 1
            ? null : $"{id}: só aceita {{\"Enabled\": true|false}}";

    private static string? Players(JsonNode? node)
    {
        try
        {
            return node.Deserialize<PlayerRules>(ScenarioLoaderV2.PlayersJson) is null ? "Players: bloco inválido" : null;
        }
        catch (JsonException e)
        {
            return $"Players: {e.Message}";
        }
    }

    private static string[] Names(string list) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, string> Map(params (string Path, string Key)[] pairs) => pairs.ToDictionary(p => p.Path, p => p.Key);

    private static Dictionary<string, IReadOnlyList<string>> Only(params (string Path, string Fields)[] pairs) =>
        pairs.ToDictionary(p => p.Path, p => (IReadOnlyList<string>)Names(p.Fields));

    private static Dictionary<string, string> Reasons(params (string Why, string Ids)[] groups) =>
        groups.SelectMany(g => Names(g.Ids).Select(id => (id, g.Why))).ToDictionary(p => p.id, p => p.Why);

    private sealed class ScenarioPackBlock(string id, PackShape shape, Func<JsonObject, string?> check) : IPackBlock
    {
        public string Id => id;

        public PackShape Shape => shape;

        public Result<Unit> Validate(JsonObject scenario) => check(scenario) is { } error ? Result<Unit>.Fail(error) : Result<Unit>.Ok(Unit.Value);
    }
}
