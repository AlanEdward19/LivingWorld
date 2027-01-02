using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: todo campo numérico que um pacote pode mexer, para pôr nele um valor absurdo. A base é a vila com os blocos que nenhum cenário do jogo escreve
/// (<see cref="Unwritten"/>) e o sandbox com os catálogos dele.</summary>
internal static class ExtremeFields
{
    public sealed record Field(bool Sandbox, object[] Keys)
    {
        public override string ToString() => string.Concat(Keys.Select((k, i) => k is int n ? $"[{n}]" : i == 0 ? $"{k}" : $".{k}")) + (Sandbox ? " (sandbox)" : "");

        /// <summary>O mesmo campo em itens diferentes conta uma vez.</summary>
        public string Kind => string.Join('.', Keys.Select(k => k is int || int.TryParse((string)k, out _) ? "#" : k));
    }

    private static readonly JsonObject Village = Base(PackFixtures.Village, full: true);
    private static readonly JsonObject Sandbox = Base(PackFixtures.Sandbox, full: false);

    public static List<Field> All() =>
        [.. Walk(Village, false, []).Concat(Walk(Sandbox, true, [])).DistinctBy(f => f.Kind)];

    /// <summary>As duas bases como são, para provar que elas mesmas rodam.</summary>
    public static IEnumerable<string> Bases() => [Village.ToJsonString(), Sandbox.ToJsonString()];

    public static string With(Field field, JsonNode value)
    {
        var root = (field.Sandbox ? Sandbox : Village).DeepClone();
        JsonNode at = root;
        foreach (var key in field.Keys[..^1]) at = key is int i ? at[i]! : at[(string)key]!;
        if (field.Keys[^1] is int last) at[last] = value.DeepClone();
        else at[(string)field.Keys[^1]] = value.DeepClone();
        return root.ToJsonString();
    }

    /// <summary>Cria o mundo e roda um dia. Nulo: rodou; senão a recusa. Lança o que o motor lançar.</summary>
    public static string? Run(string scenario)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(scenario);
        if (!loaded.IsSuccess) return loaded.Error;
        loaded.Value.Clock.Run(loaded.Value.World, 24);
        return null;
    }

    private static IEnumerable<Field> Walk(JsonNode? node, bool sandbox, object[] keys)
    {
        if (node is JsonObject o)
            return o.Where(p => keys.Length > 0 || PackBlockRegistry.Default.Find(p.Key) is not null).SelectMany(p => Walk(p.Value, sandbox, [.. keys, p.Key]));
        if (node is JsonArray list) return list.SelectMany((item, i) => Walk(item, sandbox, [.. keys, i]));
        return node?.GetValueKind() == JsonValueKind.Number ? [new Field(sandbox, keys)] : [];
    }

    private static JsonObject Base(string scenario, bool full)
    {
        var root = JsonNode.Parse(scenario)!.AsObject();
        var extended = HomeLifeLoader.Extend(root);
        if (!extended.IsSuccess) throw new InvalidOperationException(extended.Error);
        if (full) Put(root, Unwritten());
        return root;
    }

    private static void Put(JsonObject into, JsonObject from)
    {
        foreach (var (key, value) in from)
            if (value is JsonObject child && into[key] is JsonObject own) Put(own, child);
            else into[key] = value?.DeepClone();
    }

    private static JsonObject Unwritten()
    {
        var root = JsonNode.Parse("""
            {
              "TradeMinAgeYears": 10, "StarvationSurvivalHours": 900, "MealTimeDeficit": 40, "SleepRecoverPerHour": 9, "SleepHungerFactor": 0.4, "SleepThirstFactor": 0.4,
              "SleepNightHours": [[0, 0], [100, 9]], "RestPlaces": {"Bed": 1, "Dwelling": 0.8, "Ground": 0.5}, "AbsorptionRingCells": 4, "MigrationOpeningWaitDays": 20,
              "InitialPantryPerMember": 7, "InitialWalletPerNpc": 77, "SurplusDrawShare": 0.1,
              "Venture": {"LocationTypeIds": [1], "EquipmentResourceId": 3, "EquipmentUnits": 2}, "Credit": {"Enabled": true, "HiringPayrollMonths": 7},
              "Recipes": {"91": {"Inputs": {"3": 1}, "Outputs": {"91": 3}, "RequiresCellResource": 2, "MaxWorkersPerCycle": 2,
                "Tool": {"ResourceId": 3, "KitPerWorker": 1, "WearPerWorkerYear": 0.5, "UntooledOutput": 0.5}}},
              "BuildingRecipes": {"91": {"Inputs": {"3": 5}, "TicksToBuild": 10, "HousingCapacityProvided": 2, "Workplace": {"LocationTypeId": 1, "MaxVacancies": 2},
                "Lodging": {"RentPerMonth": 10, "GraceMonths": 2, "NightlyRate": 1, "GuestMinDistance": 3},
                "Pricing": {"BaseValue": 100, "RentYieldPerMonth": 0.01, "CentralityWeight": 0.1, "AmenityWeight": 0.1, "AmenityRadius": 5, "WaterfrontWeight": 0.1,
                  "DemandSensitivity": 0.1, "MinMultiplier": 0.5, "MaxMultiplier": 2}}},
              "Resources": [{"Id": 91, "Preparation": "Prepared", "Edible": true}, {"Id": 92, "Preparation": "Raw", "Edible": true}],
              "ProcessRecipes": [{"Kind": "CollectWater", "OutputResourceId": 91, "OutputQuantity": 2, "DurationTicks": 3}],
              "Disease": {"Enabled": true, "OutbreakPopulationThreshold": 5, "OutbreakDailyChance": 0.5,
                "Diseases": [{"Id": 91, "ContagionPerContactDay": 0.2, "Lethality": 0.1, "DurationDays": 5, "ImmunityDays": 10}]},
              "Climate": {"Enabled": true, "MinMilli": 700, "MaxMilli": 1200, "MeanMilli": 1000, "StdDevMilli": 100, "Persistence": 0.2, "SharedShare": 0.5},
              "Theft": {"Enabled": true, "DesperateBelow": 30, "PersonalityThreshold": 60, "BaseSuccess": 0.5, "DiscoveryChance": 0.5, "MaxLootFraction": 0.5,
                "GuardProfessionId": 1, "GuardEffect": 0.5},
              "Paving": {"Enabled": true, "AxisMax": 10, "MinSkill": 20, "SpreadAffinity": 0.5},
              "Ontogeny": {"Enabled": true, "LateRecoveryFactor": 0.5, "MissedWindowKeep": 0.5, "RegressionLoss": 0.1, "AttentionPerCaregiver": 0.5},
              "Appearance": {"Heritability": 0.5, "AttractionWeight": 0.2},
              "Extraordinary": {"Enabled": true, "Prevalence": 0.5, "CulturalResponses": [{"CultureId": 1, "Manifestation": "luz", "Response": "medo"}],
                "Descriptors": [{"Id": "brisa", "Source": "dom", "Effects": ["npc.thirst:-20"], "Mode": "Active", "Reliability": "Guaranteed", "SenescenceRateMultiplier": 0.5,
                  "Appearance": {"ScaleMultiplier": 1.2}, "NeedSubstitution": {"ReplacesNeed": "Hunger", "ResourceId": 3, "UnitsPerUse": 1}}]}
            }
            """)!.AsObject();
        root["Ontogeny"]!["Milestones"] = new JsonArray([.. Enum.GetNames<LivingWorld.Domain.Ontogeny.DevelopmentAxis>().Select(a => new JsonObject
        {
            ["Id"] = a, ["Axis"] = a, ["Threshold"] = 1, ["WindowStartYears"] = 0.5, ["WindowMedianYears"] = 1, ["WindowLimitYears"] = 2,
        })]);
        root["Ontogeny"]!["Requirements"] = new JsonObject(Enum.GetNames<ActionType>().Select(a => KeyValuePair.Create(a, (JsonNode?)new JsonObject { ["Axis"] = "GrossMotor", ["Threshold"] = 0.3 })));
        root["CityLayout"] = JsonSerializer.SerializeToNode(new CityLayoutRules { SidewalkCells = 1, Sizes = new() { HouseholdsPerHouse = 1 } });
        root["Reproduction"] = JsonSerializer.SerializeToNode(ReproductionRules.Default);
        root["Invention"] = new JsonObject { ["Cargo"] = JsonSerializer.SerializeToNode(new LivingWorld.Domain.Invention.CargoRules()), ["Haul"] = JsonSerializer.SerializeToNode(new LivingWorld.Domain.Invention.HaulRules()) };
        root["Invention"]!["Air"] = JsonSerializer.SerializeToNode(new LivingWorld.Domain.Invention.AirRules(), new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
        root["Players"] = JsonSerializer.SerializeToNode(new PlayerRules(), ScenarioPackBlocks.PlayersStrict);
        root["Fire"] = JsonNode.Parse("""{"Causes":[{"Id":"cozinha","Kind":"hearth","Rate":0.01,"HeatPm":80}],"Fuels":{"WoodsPm":300},"PipedLitresPerMinute":15,"Brigade":{"ArrivesMinutes":10,"LitresPerMinute":1000}}""");
        root["Cosmos"] = JsonNode.Parse(PackFixtures.Read("cosmos", "solar.json"))!["Cosmos"]!.DeepClone();
        root["Climate"]!["Weather"] = JsonSerializer.SerializeToNode(WeatherRules.Default with { Planet = PlanetRules.Default with { Tectonics = new TectonicsRules() } });
        root["Extraordinary"]!["Genetics"] = JsonSerializer.SerializeToNode(new LivingWorld.Domain.Extraordinary.PowerGenetics(), new JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        });
        return root;
    }
}
