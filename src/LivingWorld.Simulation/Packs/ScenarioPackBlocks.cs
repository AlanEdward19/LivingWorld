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
        ("é o período que escolhe os pacotes; um pacote não liga outro (use requires)", PeriodPacks.Key),
        ("é encanamento do arquivo de cenário", "CatalogExtends objectsFormat BillUses"),
        ("é limite de desempenho do motor", "MaxAliveNpcs MaxBytesPerNpcPerYear MaxActionSelectionSteps MaterializationIdleTicksBeforeEligible"));

    public static IEnumerable<IPackBlock> All =>
    [
        .. Group(MapScenarioLoader.Load, "TerrainIds[] BiomeIds[] ResourceIds[] CostWeights", readsMap: true),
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
        .. Group(json => ObjectCatalogScenarioLoader.Load(JsonNode.Parse(json)!.AsObject()), "Objects[] Furnishings FurnishingsLeftOut FamilyBeds Rooms Needs[] NeedStartJitter "
            + "NeedStartCurve NeedCritical AutoLight DayPlan Symptoms Clothes Social Moods Careers Home Spoilage Shopping Illness Pregnancy Wear Repair"),
        new ScenarioPackBlock("Players", Shapes("Players"), root => Players(root["Players"])),
        new ScenarioPackBlock("Invention", Shapes("Invention"), Invention),
        .. Names("Crime Brain NaturalWater CropYear").Select(id => new ScenarioPackBlock(id, Shapes(id), root => Toggle(root, id))),
    ];

    // no texto das listas acima: "[]" = lista, "?" = sim ou não, "=" = texto, "#" = número, nada = objeto
    private static IPackBlock Block(string mark, Func<JsonObject, Result<object?>> read, bool readsMap = false)
    {
        var kind = mark[^1] switch { ']' => PackValue.List, '?' => PackValue.Boolean, '=' => PackValue.Text, '#' => PackValue.Number, _ => PackValue.Object };
        var id = mark.TrimEnd('[', ']', '?', '=', '#');
        return new ScenarioPackBlock(id, Shapes(id) with { Kind = kind }, read, readsMap);
    }

    private static PackShape Shapes(string id) => id switch
    {
        "TerrainIds" or "BiomeIds" or "ResourceIds" or "ProfessionIds" or "CultureIds" or "LocationTypeIds" or "MarketLocationTypeIds" or "CraftLocationTypeIds" =>
            new PackShape(Sets: [id]),
        "Dynamics" => new PackShape(
            Keys: Map(("Dynamics.ProfessionBiases", "ProfessionId"), ("Dynamics.SkillBiases", "SkillId")),
            Append: ["Dynamics.TransformationRules"]),
        "Rhythm" => new PackShape(Append: ["Rhythm.Shifts"]), // o primeiro turno que serve vence: o acréscimo nunca muda o de um ofício que já tinha
        "Resources" => new PackShape(Keys: Map(("Resources", "Id")), Replaceable: false),
        "ProcessRecipes" => new PackShape(Append: ["ProcessRecipes"], Replaceable: false),
        "Extraordinary" => new PackShape(Append: ["Extraordinary.CulturalResponses"]),
        "Players" => new PackShape(AnyCase: true),
        "Naming" => new PackShape(Keys: Map(("Naming.Cultures", "Culture"))),
        "Objects" => new PackShape(Defaults: new Dictionary<string, int> { ["objectsFormat"] = LivingWorld.Domain.Objects.ObjectCatalog.CurrentFormat }),
        "Recipes" or "BuildingRecipes" => new PackShape(Atomic: [$"{id}.*"]),
        "Furnishings" => new PackShape(Append: ["Furnishings.*"], Replaceable: false),
        "Wear" or "Repair" => new PackShape(Keys: Map(($"{id}.items", "object"))),
        "Spoilage" or "Shopping" => new PackShape(Keys: Map(("Spoilage.items", "resource"), ("Shopping.supply", "resource"))),
        _ => PackShape.Default,
    };

    private static IEnumerable<IPackBlock> Group<T>(Func<string, Result<T>> load, string ids, bool readsMap = false) =>
        Names(ids).Select(id => Block(id, root =>
        {
            var loaded = load(root.ToJsonString());
            return loaded.IsSuccess ? Result<object?>.Ok(new[] { loaded.Value }) : Result<object?>.Fail(loaded.Error!);
        }, readsMap));

    /// <summary>Os blocos que só ligam ou desligam uma regra: o motor lê <c>Enabled</c> e mais nada.</summary>
    private static Result<object?> Toggle(JsonObject root, string id)
    {
        var block = root[id] as JsonObject;
        if (block?.FirstOrDefault(p => p.Key != "Enabled").Key is { } other) return Result<object?>.Fail($"{id}.{other}: campo desconhecido (só aceita Enabled)");
        return block?["Enabled"] is JsonValue v && v.TryGetValue(out bool _) ? Result<object?>.Ok(null) : Result<object?>.Fail($"{id}.Enabled: true ou false");
    }

    /// <summary><c>Invention</c>: ligar ou desligar (<c>Enabled</c>) e os blocos opcionais dela, cada um conferido campo a campo pelo leitor do cenário.</summary>
    private static Result<object?> Invention(JsonObject root)
    {
        if (root["Invention"] is JsonObject block && block.ContainsKey("Chemistry"))
        {
            var rules = ChemistryScenarioBlock.Read(root.ToJsonString(), WorldRulesScenarioLoader.LoadDisease(root.ToJsonString()).Value ?? LivingWorld.Domain.Health.DiseaseRules.Disabled);
            if (!rules.IsSuccess) return Result<object?>.Fail(rules.Error!);
            var rest = block.DeepClone().AsObject();
            rest.Remove("Chemistry");
            if (rest.Count == 0) return Result<object?>.Ok(null);
            root = new JsonObject { ["Invention"] = rest };
        }

        return Toggle(root, "Invention");
    }

    internal static readonly JsonSerializerOptions PlayersStrict = new(ScenarioLoaderV2.PlayersJson) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private static Result<object?> Players(JsonNode? node)
    {
        try
        {
            return node.Deserialize<PlayerRules>(PlayersStrict) is null ? Result<object?>.Fail("Players: bloco inválido") : Result<object?>.Ok(null);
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

    private sealed class ScenarioPackBlock(string id, PackShape shape, Func<JsonObject, Result<object?>> read, bool readsMap = false) : IPackBlock
    {
        public string Id => id;

        public PackShape Shape => shape;

        public bool ReadsMap => readsMap;

        public Result<Unit> Validate(JsonObject scenario) => read(scenario) is { IsSuccess: false } wrong ? Result<Unit>.Fail(wrong.Error!) : Result<Unit>.Ok(Unit.Value);

        public object? Read(JsonObject scenario) => read(scenario).Value;
    }
}
