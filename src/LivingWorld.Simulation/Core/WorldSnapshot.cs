using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Flora;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Serialization;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Simulation.Core;

/// <summary>Serialização completa do mundo e as duas funções de hash:
/// canônico (o que alimenta decisão) e volátil (o resto). Ambas construídas por reflexão sobre
/// as propriedades públicas de <see cref="WorldState"/> — um campo novo sem
/// <see cref="CanonicalAttribute"/> nem <see cref="VolatileAttribute"/> não entra em nenhum
/// hash, o que o teste de cobertura (LivingWorld.Tests) detecta.</summary>
public static class WorldSnapshot
{
    internal static JsonSerializerOptions SnapshotJsonOptions { get; } = new()
    {
        Converters =
        {
            new JsonStringEnumConverter(), new ResourceTypeKeyConverter(), new ResourceLocationKeyConverter(),
            new RelationshipKeyConverter(), new RelationshipDeltaKeyConverter(),
            new MapCellJsonConverter(), new MapGeologyJsonConverter(),
        },
        PropertyNameCaseInsensitive = true,
    };

    private static JsonSerializerOptions JsonOptions => SnapshotJsonOptions;

    /// <summary>As opções com que todo valor do snapshot é gravado: para quem lê um pedaço dele sem montar o mundo (#690).</summary>
    public static JsonSerializerOptions PersistedJson => SnapshotJsonOptions;

    private static readonly PropertyInfo[] Properties =
        typeof(WorldState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Toda propriedade pública persistível — exclui <see cref="EphemeralAttribute"/>
    /// (sessão/LOD/cognição reconstruídos ao reidratar).</summary>
    public static string Serialize(WorldState world)
    {
        var json = BuildJson(world, static p =>
            p.GetCustomAttribute<EphemeralAttribute>() is null);
        SnapshotLean.Apply(json);
        SnapshotStringInterning.Apply(json);
        return json.ToJsonString(JsonOptions);
    }

    /// <summary>Copia o mundo agora e devolve a escrita do texto, que corre em qualquer thread enquanto ele segue. <see cref="Deserialize"/> lê o mesmo mundo que leria de
    /// <see cref="Serialize"/>; só as strings repetidas não vão para a tabela.</summary>
    public static Func<string> SerializeAside(WorldState world)
    {
        var capture = Snapshot.WorldJsonCapture.Of(world);
        return () =>
        {
            using (capture) return capture.Text();
        };
    }

    public static string CanonicalHash(WorldState world) =>
        Snapshot.IncrementalHasher.Compute(world, useCache: true);

    /// <summary>Mesmo resultado que <see cref="CanonicalHash"/> via fragmentos por entidade.</summary>
    internal static string CanonicalHashFromEntityParts(WorldState world) =>
        Snapshot.IncrementalHasher.Compute(world, useCache: true);

    /// <summary>SHA-256 do objeto <c>{"Nome":valor,...}</c> das propriedades voláteis em ordem de nome (efêmeras inclusive).</summary>
    public static string VolatileHash(WorldState world) => WorldJsonCapture.VolatileHashOf(world);

    public static WorldState Deserialize(string json) => FromNode(JsonNode.Parse(json)!.AsObject());

    /// <summary>Árvore persistível do mundo, sem o interning de strings: é a forma que o codec posicional e os diffs
    /// consomem (a tabela de strings do binário já deduplica).</summary>
    internal static JsonObject BuildPersistentTree(WorldState world) =>
        BuildJson(world, static p => p.GetCustomAttribute<EphemeralAttribute>() is null);

    /// <summary>Reidrata o mundo de uma árvore já em memória (leitor binário), sem passar por texto JSON.</summary>
    internal static WorldState FromNode(JsonObject node)
    {
        SnapshotStringInterning.Resolve(node);
        SnapshotLean.Resolve(node);
        LegacyTechnology.Convert(node); // #175

        var calendar = node["Calendar"].Deserialize<WorldCalendar>(JsonOptions)!;
        // ADR-0050: save antigo (só horas) entra como o começo da hora; o conversor lê também o resto dentro da hora
        var currentDate = WorldDate.FromMilliseconds(calendar, node["CurrentDate"].Deserialize<WorldDate>(JsonOptions).TotalMilliseconds);
        var seed = node["Seed"]!.Deserialize<ulong>();
        var map = node["Map"].Deserialize<WorldMap>(JsonOptions)!;
        var populationCatalog = node["PopulationCatalog"].Deserialize<PopulationCatalog>(JsonOptions)!;
        var populationRules = node["PopulationRules"].Deserialize<PopulationRules>(JsonOptions)!;
        var needsRules = node["NeedsRules"].Deserialize<NeedsRules>(JsonOptions)!;
        if (node["NeedsRules"]!["Psyche"] is null) needsRules = needsRules with { Psyche = new() }; // salvo antes da mente: sem as regras que vieram depois dela
        var actionCatalog = node["ActionCatalog"].Deserialize<ActionCatalog>(JsonOptions)!;
        var lifeStageRules = node["LifeStageRules"].Deserialize<LifeStageRules>(JsonOptions)!;
        var rngStreams = node["RngStreams"].Deserialize<List<RngStreamState>>(JsonOptions)!;
        var pendingEvents = node["PendingEvents"].Deserialize<List<ScheduledEvent>>(JsonOptions)!;
        var npcWakes = node.TryGetPropertyValue("PendingNpcWakes", out var npcWakesNode) && npcWakesNode is not null
            ? npcWakesNode.Deserialize<List<PendingNpcWake>>(JsonOptions)!
            : [];
        pendingEvents = ExtractLegacyNpcWakes(pendingEvents, npcWakes);
        var nextEventId = node["NextEventId"]!.Deserialize<long>();
        var nextHistoryEventId = node.TryGetPropertyValue("NextHistoryEventId", out var nextHistoryNode)
            && nextHistoryNode is not null
            ? nextHistoryNode.Deserialize<long>()
            : 0L;
        var exampleCounts = node["ExampleTickCounts"].Deserialize<Dictionary<TickFrequency, long>>(JsonOptions)!;
        var npcs = node["Npcs"].Deserialize<List<Npc>>(JsonOptions)!;
        var households = node["Households"].Deserialize<List<Household>>(JsonOptions)!;
        var nextNpcId = node["NextNpcId"]!.Deserialize<long>();
        var nextHouseholdId = node["NextHouseholdId"]!.Deserialize<long>();
        var branchId = new BranchId(node["BranchId"]!["Value"]!.Deserialize<long>());
        var moneyMinted = new Money(node["MoneyMinted"]!["Amount"]!.Deserialize<long>());
        var moneyDestroyed = new Money(node["MoneyDestroyed"]!["Amount"]!.Deserialize<long>());
        var economyRules = node["EconomyRules"].Deserialize<EconomyRules>(JsonOptions)!;
        var economyCatalog = node["EconomyCatalog"].Deserialize<EconomyCatalog>(JsonOptions)!;
        var workplaces = node["Workplaces"].Deserialize<List<Workplace>>(JsonOptions)!;
        var nextWorkplaceId = node["NextWorkplaceId"]!.Deserialize<long>();
        var familyRules = node["FamilyRules"].Deserialize<FamilyRules>(JsonOptions)!;
        var bodyRules = node.TryGetPropertyValue("BodyRules", out var bodyNode) && bodyNode is not null
            ? bodyNode.Deserialize<BodyRules>(JsonOptions)!
            : BodyRules.Default;
        var relationships = node["Relationships"].Deserialize<Dictionary<RelationshipKey, Relationship>>(JsonOptions)!;
        var cities = node["Cities"].Deserialize<List<City>>(JsonOptions)!;
        var buildings = node["Buildings"].Deserialize<List<Building>>(JsonOptions)!;
        var nextBuildingId = node["NextBuildingId"]!.Deserialize<long>();
        var cityRules = node["CityRules"].Deserialize<CityRules>(JsonOptions)!;
        // #659 (AD-421): na planta gravada antes destes campos eles ficam nulos, e não no padrão de hoje: a casa sem posição gravada segue no
        // mesmo lugar e o mundo reaberto dá o mesmo hash canônico (o campo nulo não é escrito)
        if (cityRules.Layout is { } layout && node["CityRules"]!["Layout"] is JsonObject saved)
            cityRules = cityRules with
            {
                Layout = layout with
                {
                    LaneWidthCells = saved.ContainsKey(nameof(layout.LaneWidthCells)) ? layout.LaneWidthCells : null,
                    RowGapCells = saved.ContainsKey(nameof(layout.RowGapCells)) ? layout.RowGapCells : null,
                    SquareMapShare = saved.ContainsKey(nameof(layout.SquareMapShare)) ? layout.SquareMapShare : null,
                },
            };
        var cityCatalog = node["CityCatalog"].Deserialize<CityCatalog>(JsonOptions)!;
        var perfRules = node.TryGetPropertyValue("PerfRules", out var perfNode) && perfNode is not null
            ? perfNode.Deserialize<PerfRules>(JsonOptions)!
            : PerfRules.Default;
        var historyRules = node.TryGetPropertyValue("HistoryRules", out var histNode) && histNode is not null
            ? histNode.Deserialize<HistoryRules>(JsonOptions)!
            : HistoryRules.Disabled;
        var facts = node.TryGetPropertyValue("Facts", out var factsNode) && factsNode is not null
            ? factsNode.Deserialize<List<Fact>>(JsonOptions)!
            : [];
        var nextFactId = node.TryGetPropertyValue("NextFactId", out var nextFactNode) && nextFactNode is not null
            ? nextFactNode.Deserialize<long>()
            : 0L;
        var nextReportId = node.TryGetPropertyValue("NextReportId", out var nextReportNode) && nextReportNode is not null
            ? nextReportNode.Deserialize<long>()
            : 0L;
        var reports = node.TryGetPropertyValue("Reports", out var reportsNode) && reportsNode is not null
            ? reportsNode.Deserialize<List<ReportState>>(JsonOptions)!
            : [];
        var books = node.TryGetPropertyValue("Books", out var booksNode) && booksNode is not null
            ? booksNode.Deserialize<List<Book>>(JsonOptions)!
            : [];
        var nextBookId = node.TryGetPropertyValue("NextBookId", out var nextBookNode) && nextBookNode is not null
            ? nextBookNode.Deserialize<long>()
            : 0L;
        var canonicalMemories = node.TryGetPropertyValue("CanonicalMemories", out var canonicalMemoriesNode) && canonicalMemoriesNode is not null
            ? canonicalMemoriesNode.Deserialize<List<NpcMemory>>(JsonOptions)!
            : [];
        var volatileMemories = node.TryGetPropertyValue("VolatileMemories", out var volatileMemoriesNode) && volatileMemoriesNode is not null
            ? volatileMemoriesNode.Deserialize<List<NpcMemory>>(JsonOptions)!
            : [];
        var nextMemoryId = node.TryGetPropertyValue("NextMemoryId", out var nextMemoryIdNode) && nextMemoryIdNode is not null
            ? nextMemoryIdNode.Deserialize<long>()
            : 0L;
        var name = node.TryGetPropertyValue("Name", out var nameNode) && nameNode is not null
            ? nameNode.GetValue<string>()
            : "";
        var periodId = node.TryGetPropertyValue("PeriodId", out var periodIdNode) && periodIdNode is not null
            ? periodIdNode.GetValue<string>()
            : "";
        var portals = node.TryGetPropertyValue("Portals", out var portalsNode) && portalsNode is not null
            ? portalsNode.Deserialize<List<SpatialPortal>>(JsonOptions)!
            : [];
        var restPlaceCatalog = node.TryGetPropertyValue("RestPlaceCatalog", out var restCatalogNode) && restCatalogNode is not null
            ? restCatalogNode.Deserialize<RestPlaceCatalog>(JsonOptions)!
            : RestPlaceCatalog.FromGround(needsRules.HomelessSleepEfficiency);
        var restPlaces = node.TryGetPropertyValue("RestPlaces", out var restPlacesNode) && restPlacesNode is not null
            ? restPlacesNode.Deserialize<List<RestPlace>>(JsonOptions)!
            : [];
        var nextRestPlaceId = node.TryGetPropertyValue("NextRestPlaceId", out var nextRestPlaceNode) && nextRestPlaceNode is not null
            ? nextRestPlaceNode.Deserialize<long>()
            : 0L;
        var resourceCatalog = node.TryGetPropertyValue("ResourceCatalog", out var resourceCatalogNode) && resourceCatalogNode is not null
            ? resourceCatalogNode.Deserialize<ResourceCatalog>(JsonOptions)!
            : ResourceCatalog.Empty;
        var processRecipes = node.TryGetPropertyValue("ProcessRecipes", out var processRecipesNode) && processRecipesNode is not null
            ? processRecipesNode.Deserialize<List<ProcessRecipe>>(JsonOptions)!
            : [];
        var resourceProcesses = node.TryGetPropertyValue("ResourceProcesses", out var resourceProcessesNode) && resourceProcessesNode is not null
            ? resourceProcessesNode.Deserialize<List<ResourceProcess>>(JsonOptions)!
            : [];
        var nextResourceProcessId = node.TryGetPropertyValue("NextResourceProcessId", out var nextProcessNode) && nextProcessNode is not null
            ? nextProcessNode.Deserialize<long>()
            : 0L;
        var cropBatches = node.TryGetPropertyValue("CropBatches", out var cropBatchesNode) && cropBatchesNode is not null
            ? cropBatchesNode.Deserialize<List<CropBatch>>(JsonOptions)!
            : [];
        var nextCropBatchId = node.TryGetPropertyValue("NextCropBatchId", out var nextCropNode) && nextCropNode is not null
            ? nextCropNode.Deserialize<long>()
            : 0L;
        var extraordinary = node.TryGetPropertyValue("Extraordinary", out var extraordinaryNode) && extraordinaryNode is not null
            ? extraordinaryNode.Deserialize<ExtraordinaryScenarioData>(JsonOptions)!
            : ExtraordinaryScenarioData.Disabled;
        var extraordinaryCarriers = node.TryGetPropertyValue("ExtraordinaryCarriers", out var carriersNode) && carriersNode is not null
            ? carriersNode.Deserialize<List<ExtraordinaryCarrierState>>(JsonOptions)!
            : [];
        var extraordinaryConstructs = node.TryGetPropertyValue("ExtraordinaryConstructs", out var constructsNode) && constructsNode is not null
            ? constructsNode.Deserialize<List<ExtraordinaryConstruct>>(JsonOptions)!
            : [];
        var nextExtraordinaryConstructId = node.TryGetPropertyValue(
            "NextExtraordinaryConstructId", out var nextConstructNode) && nextConstructNode is not null
            ? nextConstructNode.Deserialize<long>()
            : 0L;
        var fauna = node.TryGetPropertyValue("Fauna", out var faunaNode) && faunaNode is not null
            ? faunaNode.Deserialize<List<Animal>>(JsonOptions)!
            : [];
        var nextAnimalId = node.TryGetPropertyValue("NextAnimalId", out var nextAnimalNode) && nextAnimalNode is not null
            ? nextAnimalNode.Deserialize<long>()
            : 0L;
        var flora = node.TryGetPropertyValue("Flora", out var floraNode) && floraNode is not null
            ? floraNode.Deserialize<List<Plant>>(JsonOptions)!
            : [];
        var nextPlantId = node.TryGetPropertyValue("NextPlantId", out var nextPlantNode) && nextPlantNode is not null
            ? nextPlantNode.Deserialize<long>()
            : 0L;
        var environmentTemperatureAdjustments =
            node.TryGetPropertyValue("EnvironmentTemperatureAdjustments", out var temperatureNode)
            && temperatureNode is not null
                ? temperatureNode.Deserialize<List<EnvironmentTemperatureAdjustment>>(JsonOptions)!
                : [];
        var animalSpeciesRules = node.TryGetPropertyValue("AnimalSpeciesRules", out var animalRulesNode)
            && animalRulesNode is not null
                ? animalRulesNode.Deserialize<List<AnimalSpeciesRules>>(JsonOptions)!
                : [];
        var plantSpeciesRules = node.TryGetPropertyValue("PlantSpeciesRules", out var plantRulesNode)
            && plantRulesNode is not null
                ? plantRulesNode.Deserialize<List<PlantSpeciesRules>>(JsonOptions)!
                : [];
        var biomeSeasonTemperatureRules =
            node.TryGetPropertyValue("BiomeSeasonTemperatureRules", out var biomeSeasonNode)
            && biomeSeasonNode is not null
                ? biomeSeasonNode.Deserialize<List<BiomeSeasonTemperatureRules>>(JsonOptions)!
                : [];
        var combatEncounters =
            node.TryGetPropertyValue("CombatEncounters", out var combatNode) && combatNode is not null
                ? combatNode.Deserialize<List<CombatEncounter>>(JsonOptions)!
                : [];
        var nextCombatEncounterId =
            node.TryGetPropertyValue("NextCombatEncounterId", out var nextCombatNode)
            && nextCombatNode is not null
                ? nextCombatNode.Deserialize<long>()
                : 0L;
        var combatRules =
            node.TryGetPropertyValue("CombatRules", out var combatRulesNode) && combatRulesNode is not null
                ? combatRulesNode.Deserialize<CombatRules>(JsonOptions)!
                : CombatRules.Default;
        var tradeLedger =
            node.TryGetPropertyValue("TradeLedger", out var tradeNode) && tradeNode is not null
                ? tradeNode.Deserialize<List<TradeAggregate>>(JsonOptions)!
                : [];
        var treasuryLedger =
            node.TryGetPropertyValue("TreasuryLedger", out var treasuryNode) && treasuryNode is not null
                ? treasuryNode.Deserialize<List<TreasuryAggregate>>(JsonOptions)!
                : [];
        var diseaseRules =
            node.TryGetPropertyValue("DiseaseRules", out var diseaseRulesNode) && diseaseRulesNode is not null
                ? diseaseRulesNode.Deserialize<DiseaseRules>(JsonOptions)!
                : DiseaseRules.Disabled;
        var infections =
            node.TryGetPropertyValue("Infections", out var infectionsNode) && infectionsNode is not null
                ? infectionsNode.Deserialize<List<Infection>>(JsonOptions)!
                : [];
        var immunities =
            node.TryGetPropertyValue("Immunities", out var immunitiesNode) && immunitiesNode is not null
                ? immunitiesNode.Deserialize<List<Immunity>>(JsonOptions)!
                : [];
        var climateRules =
            node.TryGetPropertyValue("ClimateRules", out var climateRulesNode) && climateRulesNode is not null
                ? climateRulesNode.Deserialize<ClimateRules>(JsonOptions)!
                : ClimateRules.Disabled;
        var agricultureRules =
            node.TryGetPropertyValue("AgricultureRules", out var agricultureNode) && agricultureNode is not null
                ? agricultureNode.Deserialize<LivingWorld.Domain.Economy.AgricultureRules>(JsonOptions)!
                : LivingWorld.Domain.Economy.AgricultureRules.Disabled;
        var naturalWaterRules =
            node.TryGetPropertyValue("NaturalWaterRules", out var naturalWaterNode) && naturalWaterNode is not null
                ? naturalWaterNode.Deserialize<LivingWorld.Domain.Economy.NaturalWaterRules>(JsonOptions)!
                : LivingWorld.Domain.Economy.NaturalWaterRules.Disabled;
        var theftRules =
            node.TryGetPropertyValue("TheftRules", out var theftRulesNode) && theftRulesNode is not null
                ? theftRulesNode.Deserialize<TheftRules>(JsonOptions)!
                : TheftRules.Disabled;
        var pavingRules =
            node.TryGetPropertyValue("PavingRules", out var pavingRulesNode) && pavingRulesNode is not null
                ? pavingRulesNode.Deserialize<PavingRules>(JsonOptions)!
                : PavingRules.Disabled;
        var ontogenyRules =
            node.TryGetPropertyValue("OntogenyRules", out var ontogenyRulesNode) && ontogenyRulesNode is not null
                ? ontogenyRulesNode.Deserialize<LivingWorld.Domain.Ontogeny.OntogenyRules>(JsonOptions)!
                : LivingWorld.Domain.Ontogeny.OntogenyRules.Disabled;
        var objectCatalog =
            node.TryGetPropertyValue("ObjectCatalog", out var objectCatalogNode) && objectCatalogNode is not null
                ? objectCatalogNode.Deserialize<LivingWorld.Domain.Objects.ObjectCatalog>(JsonOptions)
                : null;
        var appearanceRules =
            node.TryGetPropertyValue("AppearanceRules", out var appearanceRulesNode) && appearanceRulesNode is not null
                ? appearanceRulesNode.Deserialize<AppearanceRules>(JsonOptions)
                : null;
        var technologies =
            node.TryGetPropertyValue("Technologies", out var technologiesNode) && technologiesNode is not null
                ? technologiesNode.Deserialize<List<Technology>>(JsonOptions)!
                : [];
        var climateYears =
            node.TryGetPropertyValue("ClimateYears", out var climateYearsNode) && climateYearsNode is not null
                ? climateYearsNode.Deserialize<List<ClimateYear>>(JsonOptions)!
                : [];

        var rehydrated = new WorldState(
            calendar, currentDate, seed, map, populationCatalog, populationRules, needsRules, actionCatalog,
            lifeStageRules, rngStreams, pendingEvents, nextEventId, exampleCounts, npcs, households, nextNpcId,
            nextHouseholdId, branchId, moneyMinted, moneyDestroyed, economyRules, economyCatalog, workplaces,
            nextWorkplaceId, familyRules, bodyRules, relationships, cities, buildings, nextBuildingId, cityRules, cityCatalog,
            perfRules, historyRules, facts, nextFactId, nextReportId, reports, books, nextBookId,
            canonicalMemories, volatileMemories, nextMemoryId, name, portals,
            restPlaceCatalog, restPlaces, nextRestPlaceId,
            resourceCatalog, processRecipes, resourceProcesses, nextResourceProcessId,
            cropBatches, nextCropBatchId, extraordinary, extraordinaryCarriers,
            extraordinaryConstructs, nextExtraordinaryConstructId,
            fauna, nextAnimalId, flora, nextPlantId, environmentTemperatureAdjustments,
            animalSpeciesRules, plantSpeciesRules, biomeSeasonTemperatureRules,
            nextHistoryEventId, combatEncounters, nextCombatEncounterId, combatRules, tradeLedger, treasuryLedger, diseaseRules, infections, immunities, climateRules, climateYears, theftRules, pavingRules, ontogenyRules, technologies, appearanceRules, objectCatalog, agricultureRules, naturalWaterRules);
        rehydrated.AssignPeriod(periodId);
        rehydrated.LegacyCityTechnology = node["LegacyCityTechnology"]?.GetValue<string>(); // #175: só vai de uma gravação à outra
        rehydrated.UseDearth( // #191: ausente = sem o socorro da carestia
            node.TryGetPropertyValue("DearthRules", out var dearthRulesNode) && dearthRulesNode is not null
                ? dearthRulesNode.Deserialize<LivingWorld.Domain.Economy.DearthRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Dearth", out var dearthNode) && dearthNode is not null
                ? dearthNode.Deserialize<LivingWorld.Simulation.Economy.Relief.DearthLedger>(JsonOptions) : null);
        rehydrated.AssignPacks( // #106: ausentes no mundo sem pacote e no salvo antigo
            node.TryGetPropertyValue(nameof(WorldState.Packs), out var packsNode) && packsNode is not null
                ? packsNode.Deserialize<List<LivingWorld.Simulation.Packs.AppliedPack>>(JsonOptions) : null);
        rehydrated.UsePresentation(
            node.TryGetPropertyValue(nameof(WorldState.Presentation), out var presentationNode) && presentationNode is not null
                ? presentationNode.Deserialize<LivingWorld.Simulation.Packs.Presentation.WorldPresentation>(JsonOptions) : null);
        rehydrated.DeclareNames( // #732: ausentes no mundo que não difere do período e no salvo antigo
            node.TryGetPropertyValue(nameof(WorldState.DeclaredNames), out var namesNode) && namesNode is not null
                ? namesNode.Deserialize<LivingWorld.Domain.Naming.WorldNames>(JsonOptions) : null);
        rehydrated.UseInvention(
            node.TryGetPropertyValue("InventionRules", out var inventionRulesNode) && inventionRulesNode is not null
                ? inventionRulesNode.Deserialize<LivingWorld.Domain.Invention.InventionRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Invention", out var inventionNode) && inventionNode is not null
                ? inventionNode.Deserialize<LivingWorld.Simulation.Invention.InventionLedger>(JsonOptions) : null);
        rehydrated.UseCrime( // AD-150: ausente = mundo antigo (sem briga nem corte, herança toda ao cônjuge)
            node.TryGetPropertyValue("CrimeRules", out var crimeRulesNode) && crimeRulesNode is not null
                ? crimeRulesNode.Deserialize<LivingWorld.Domain.Crime.CrimeRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Crime", out var crimeNode) && crimeNode is not null
                ? crimeNode.Deserialize<LivingWorld.Simulation.Crime.CrimeLedger>(JsonOptions) : null);
        rehydrated.UseCultures( // #115: ausente = mundo sem o bloco de cultura
            node.TryGetPropertyValue("CultureRules", out var cultureRulesNode) && cultureRulesNode is not null
                ? cultureRulesNode.Deserialize<LivingWorld.Domain.Cultures.CultureRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Cultures", out var culturesNode) && culturesNode is not null
                ? culturesNode.Deserialize<LivingWorld.Simulation.Cultures.CultureLedger>(JsonOptions) : null);
        rehydrated.UseOrganizations( // #116: ausente = mundo sem o bloco de organizações
            node.TryGetPropertyValue("OrganizationRules", out var organizationRulesNode) && organizationRulesNode is not null
                ? organizationRulesNode.Deserialize<LivingWorld.Domain.Organizations.OrganizationRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Organizations", out var organizationsNode) && organizationsNode is not null
                ? organizationsNode.Deserialize<LivingWorld.Simulation.Organizations.OrganizationLedger>(JsonOptions) : null);
        rehydrated.RestoreDiseases( // #166: ausente = nenhuma doença nasceu no mundo
            node.TryGetPropertyValue("Diseases", out var diseasesNode) && diseasesNode is not null
                ? diseasesNode.Deserialize<DiseaseLedger>(JsonOptions) : null);
        rehydrated.RestoreHouseholdCare( // #151: ausente = ninguém precisa de cuidado
            node.TryGetPropertyValue("HouseholdCare", out var careNode) && careNode is not null
                ? careNode.Deserialize<LivingWorld.Simulation.Population.Family.CareLedger>(JsonOptions) : null);
        rehydrated.UseRailways( // #1505: ausente = mundo sem linha de trem
            node.TryGetPropertyValue("RailRules", out var railRulesNode) && railRulesNode is not null
                ? railRulesNode.Deserialize<LivingWorld.Domain.Railways.RailRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Railways", out var railwaysNode) && railwaysNode is not null
                ? railwaysNode.Deserialize<LivingWorld.Simulation.Railways.RailLedger>(JsonOptions) : null);
        rehydrated.UsePress( // #1566: ausente = mundo sem imprensa
            node.TryGetPropertyValue("PressRules", out var pressRulesNode) && pressRulesNode is not null
                ? pressRulesNode.Deserialize<LivingWorld.Domain.Press.PressRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Press", out var pressNode) && pressNode is not null
                ? pressNode.Deserialize<LivingWorld.Simulation.Press.PressLedger>(JsonOptions) : null);
        rehydrated.UseEmergencies( // #1369: ausente = mundo sem emergências
            node.TryGetPropertyValue("EmergencyRules", out var emergencyRulesNode) && emergencyRulesNode is not null
                ? emergencyRulesNode.Deserialize<LivingWorld.Domain.Emergencies.EmergencyRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Emergencies", out var emergenciesNode) && emergenciesNode is not null
                ? emergenciesNode.Deserialize<LivingWorld.Simulation.Emergencies.EmergencyLedger>(JsonOptions) : null);
        rehydrated.UseNeighborhoods( // #1367: ausente = cidade sem bairros
            node.TryGetPropertyValue("Neighborhoods", out var neighborhoodsNode) && neighborhoodsNode is not null
                ? neighborhoodsNode.Deserialize<LivingWorld.Domain.Cities.NeighborhoodRules>(JsonOptions) : null);
        rehydrated.UseTransit( // #1367: ausente = mundo sem linha de ônibus
            node.TryGetPropertyValue("TransitRules", out var transitRulesNode) && transitRulesNode is not null
                ? transitRulesNode.Deserialize<LivingWorld.Domain.Transit.TransitRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Transit", out var transitNode) && transitNode is not null
                ? transitNode.Deserialize<LivingWorld.Simulation.Transit.TransitLedger>(JsonOptions) : null);
        rehydrated.UseFire( // #210: ausente = mundo que não pega fogo
            node.TryGetPropertyValue("FireRules", out var fireRulesNode) && fireRulesNode is not null
                ? fireRulesNode.Deserialize<LivingWorld.Domain.Fire.FireRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Fire", out var fireNode) && fireNode is not null
                ? fireNode.Deserialize<LivingWorld.Simulation.Fire.FireLedger>(JsonOptions) : null);
        rehydrated.RestoreHonor( // AD-183: ausente = ninguém fez nada de que se fale
            node.TryGetPropertyValue("Honor", out var honorNode) && honorNode is not null
                ? honorNode.Deserialize<LivingWorld.Simulation.Population.Naming.HonorLedger>(JsonOptions) : null);
        rehydrated.UsePresence( // #68: ausente = nenhuma mecânica exige encontro
            node.TryGetPropertyValue("PresenceRules", out var presenceNode) && presenceNode is not null
                ? presenceNode.Deserialize<LivingWorld.Domain.Population.Presence.PresenceRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Encounters", out var encountersNode) && encountersNode is not null
                ? encountersNode.Deserialize<LivingWorld.Simulation.Population.Presence.EncounterLedger>(JsonOptions) : null);
        rehydrated.RestoreCredit( // AD-155: ausente = nunca houve crédito
            node.TryGetPropertyValue("Credit", out var creditNode) && creditNode is not null
                ? creditNode.Deserialize<LivingWorld.Simulation.Economy.Credit.CreditLedger>(JsonOptions) : null);
        rehydrated.RestoreDayLabour( // #172: ausente = ninguém por dia nem parado
            node.TryGetPropertyValue("DayLabour", out var dayLabourNode) && dayLabourNode is not null
                ? dayLabourNode.Deserialize<LivingWorld.Simulation.Economy.Labor.Daily.DayLabourLedger>(JsonOptions) : null);
        rehydrated.RestoreTitles( // #171: ausente = ninguém é dono de casa nem de terra
            node.TryGetPropertyValue("Titles", out var titlesNode) && titlesNode is not null
                ? titlesNode.Deserialize<LivingWorld.Simulation.Economy.Tenure.TitleLedger>(JsonOptions) : null);
        rehydrated.RestorePossession( // AD-197f: ausente = ninguém estranhou ninguém
            node.TryGetPropertyValue("Possession", out var possessionNode) && possessionNode is not null
                ? possessionNode.Deserialize<LivingWorld.Simulation.Players.PossessionLedger>(JsonOptions) : null);
        rehydrated.RestoreAfterlife( // #217: ausente = ninguém pode voltar, assombra ou lembra de outra vida
            node.TryGetPropertyValue("Afterlife", out var afterlifeNode) && afterlifeNode is not null
                ? afterlifeNode.Deserialize<LivingWorld.Simulation.Extraordinary.Afterlife.AfterlifeLedger>(JsonOptions) : null);
        rehydrated.RestoreReturnNews( // #63: ausente = nenhuma notícia de volta corre
            node.TryGetPropertyValue("ReturnNews", out var returnNewsNode) && returnNewsNode is not null
                ? returnNewsNode.Deserialize<LivingWorld.Simulation.Players.ReturnNewsLedger>(JsonOptions) : null);
        rehydrated.RestoreLifeOffers( // #955: ausente = nenhuma proposta a quem um jogador conduz
            node.TryGetPropertyValue("LifeOffers", out var lifeOffersNode) && lifeOffersNode is not null
                ? lifeOffersNode.Deserialize<LivingWorld.Simulation.Players.LifeOfferLedger>(JsonOptions) : null);
        rehydrated.RestoreFavors( // #1444: ausente = ninguém pediu nada a ninguém
            node.TryGetPropertyValue("Favors", out var favorsNode) && favorsNode is not null
                ? favorsNode.Deserialize<LivingWorld.Simulation.Favors.FavorLedger>(JsonOptions) : null);
        rehydrated.SetLyingDead( // #1188: ausente = nenhum corpo no chão
            node.TryGetPropertyValue("LyingDead", out var lyingNode) && lyingNode is not null
                ? lyingNode.Deserialize<List<LivingWorld.Domain.Population.LyingBody>>(JsonOptions) : null);
        rehydrated.SetBurials( // #1461: ausente = ninguém a caminho do túmulo
            node.TryGetPropertyValue("Burials", out var burialsNode) && burialsNode is not null
                ? burialsNode.Deserialize<List<LivingWorld.Domain.Population.Burial>>(JsonOptions) : null);
        rehydrated.SetGraves(
            node.TryGetPropertyValue("Graves", out var gravesNode) && gravesNode is not null
                ? gravesNode.Deserialize<List<LivingWorld.Domain.Population.Burial>>(JsonOptions) : null);
        rehydrated.RestoreDeathNews( // #144: ausente = ninguém espera notícia de morte
            node.TryGetPropertyValue("DeathNews", out var deathNewsNode) && deathNewsNode is not null
                ? deathNewsNode.Deserialize<LivingWorld.Simulation.Cognition.DeathNewsLedger>(JsonOptions) : null);
        rehydrated.RestoreStranded( // #201: ausente = nenhuma pequena só na rua
            node.TryGetPropertyValue("Stranded", out var strandedNode) && strandedNode is not null
                ? strandedNode.Deserialize<LivingWorld.Simulation.Population.Family.StrandedLedger>(JsonOptions) : null);
        rehydrated.RestoreSnares( // #1361: ausente = ninguém armou nada contra quem corre
            node.TryGetPropertyValue("Snares", out var snaresNode) && snaresNode is not null
                ? snaresNode.Deserialize<LivingWorld.Simulation.Players.SnareLedger>(JsonOptions) : null);
        rehydrated.SetGroundMarks( // #1369: ausente = nenhum gelo nem queimadura de poder no chão
            node.TryGetPropertyValue("GroundMarks", out var marksNode) && marksNode is not null
                ? marksNode.Deserialize<List<LivingWorld.Simulation.Extraordinary.Realtime.ElementMark>>(JsonOptions) : null);
        rehydrated.RestoreDoubleLives( // #1369: ausente = ninguém leva vida dupla
            node.TryGetPropertyValue("DoubleLives", out var doublesNode) && doublesNode is not null
                ? doublesNode.Deserialize<List<LivingWorld.Simulation.Players.HiddenLife>>(JsonOptions) : null);
        rehydrated.RestoreLifts( // #1361: ausente = ninguém espera resposta para levar alguém nos braços
            node.TryGetPropertyValue("Lifts", out var liftsNode) && liftsNode is not null
                ? liftsNode.Deserialize<LivingWorld.Simulation.Players.LiftLedger>(JsonOptions) : null);
        rehydrated.RestoreHotbars( // #1452: ausente = ninguém arrumou a barra de atalhos
            node.TryGetPropertyValue("Hotbars", out var hotbarsNode) && hotbarsNode is not null
                ? hotbarsNode.Deserialize<LivingWorld.Simulation.Players.HotbarLedger>(JsonOptions) : null);
        rehydrated.RestoreTrees( // #243: ausente = nenhuma árvore foi cortada
            node.TryGetPropertyValue("Trees", out var treesNode) && treesNode is not null
                ? treesNode.Deserialize<LivingWorld.Simulation.Players.TreeLedger>(JsonOptions) : null);
        rehydrated.RestoreMines( // #308: ausente = ninguém minerou
            node.TryGetPropertyValue("Mines", out var minesNode) && minesNode is not null
                ? minesNode.Deserialize<LivingWorld.Simulation.Economy.Mining.MineLedger>(JsonOptions) : null);
        rehydrated.SetPowerOrigins( // ADR-0073: ausente = nenhuma origem declarada
            node.TryGetPropertyValue("PowerOrigins", out var originsNode) && originsNode is not null
                ? originsNode.Deserialize<LivingWorld.Domain.Extraordinary.PowerOriginState>(JsonOptions) : null);
        rehydrated.SetPowerStudy( // #1371: ausente = ninguém estuda poder
            node.TryGetPropertyValue("PowerStudy", out var studyNode) && studyNode is not null
                ? studyNode.Deserialize<LivingWorld.Simulation.Extraordinary.Study.StudyLedger>(JsonOptions) : null);
        rehydrated.RestoreLights( // #258: ausente = nenhuma luz de catálogo ligada
            node.TryGetPropertyValue("Lights", out var lightsNode) && lightsNode is not null
                ? lightsNode.Deserialize<LivingWorld.Simulation.Objects.LightLedger>(JsonOptions) : null);
        rehydrated.RestoreDoors( // #325: ausente = toda porta no estado de partida do dado
            node.TryGetPropertyValue("DoorStates", out var doorsNode) && doorsNode is not null
                ? doorsNode.Deserialize<LivingWorld.Simulation.Objects.DoorLedger>(JsonOptions) : null);
        rehydrated.RestoreFood( // #322: ausente = a comida das casas não estraga
            node.TryGetPropertyValue("Food", out var foodNode) && foodNode is not null
                ? foodNode.Deserialize<LivingWorld.Simulation.Objects.FoodLedger>(JsonOptions) : null);
        rehydrated.RestoreFaith( // #305: ausente = ninguém praticou nada
            node.TryGetPropertyValue("Faith", out var faithNode) && faithNode is not null
                ? faithNode.Deserialize<LivingWorld.Simulation.Objects.FaithLedger>(JsonOptions) : null);
        rehydrated.RestoreIllness( // #321: ausente = ninguém adoeceu no sandbox
            node.TryGetPropertyValue("Illness", out var illnessNode) && illnessNode is not null
                ? illnessNode.Deserialize<LivingWorld.Simulation.Objects.IllnessLedger>(JsonOptions) : null);
        rehydrated.RestoreMakings( // #304: ausente = ninguém inventou nada
            node.TryGetPropertyValue("Makings", out var makingsNode) && makingsNode is not null
                ? makingsNode.Deserialize<LivingWorld.Simulation.Objects.MakingLedger>(JsonOptions) : null);
        rehydrated.RestoreCareers( // #263: ausente = ninguém tem carreira nem conta
            node.TryGetPropertyValue("Careers", out var careersNode) && careersNode is not null
                ? careersNode.Deserialize<LivingWorld.Simulation.Careers.CareerLedger>(JsonOptions) : null);
        rehydrated.UsePlayers( // AD-196: ausente = regras padrão do jogador
            node.TryGetPropertyValue("PlayerRules", out var playerRulesNode) && playerRulesNode is not null
                ? playerRulesNode.Deserialize<LivingWorld.Domain.Population.PlayerRules>(JsonOptions) : null);
        rehydrated.UseBrain( // AD-142: ausente = experimento desligado
            node.TryGetPropertyValue("BrainRules", out var brainRulesNode) && brainRulesNode is not null
                ? brainRulesNode.Deserialize<LivingWorld.Domain.Cognition.BrainRules>(JsonOptions) : null);
        rehydrated.UseGround( // AD-176: ausente = mundo antigo (o chão começa sem trilha)
            node.TryGetPropertyValue("Ground", out var groundNode) && groundNode is not null
                ? groundNode.Deserialize<LivingWorld.Simulation.Cities.Streets.GroundLedger>(JsonOptions) : null);
        rehydrated.UseWeather( // AD-180: ausente = mundo antigo ou tempo desligado (o tempo nasce no próximo dia)
            node.TryGetPropertyValue("Weather", out var weatherNode) && weatherNode is not null
                ? weatherNode.Deserialize<LivingWorld.Simulation.Climate.WeatherLedger>(JsonOptions) : null);
        rehydrated.UseHearth( // #189: ausente = mundo sem lenha, roupa de inverno nem candeia
            node.TryGetPropertyValue("HearthRules", out var hearthRulesNode) && hearthRulesNode is not null
                ? hearthRulesNode.Deserialize<LivingWorld.Domain.Hearth.HearthRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Hearth", out var hearthNode) && hearthNode is not null
                ? hearthNode.Deserialize<LivingWorld.Simulation.Hearth.HearthLedger>(JsonOptions) : null);
        rehydrated.UseWildlife( // #167: ausente = mundo sem idade nem porte de animal, sem caça
            node.TryGetPropertyValue("WildlifeRules", out var wildRulesNode) && wildRulesNode is not null
                ? wildRulesNode.Deserialize<LivingWorld.Domain.Ecology.WildlifeRules>(JsonOptions) : null,
            node.TryGetPropertyValue("Wildlife", out var wildNode) && wildNode is not null
                ? wildNode.Deserialize<LivingWorld.Simulation.Wildlife.WildLedger>(JsonOptions) : null);
        rehydrated.UsePoolLife( // #212: ausente = quem sai do agregado chega sozinho
            node.TryGetPropertyValue("PoolLife", out var poolLifeNode) && poolLifeNode is not null
                ? poolLifeNode.Deserialize<LivingWorld.Domain.Cities.PoolLifeRules>(JsonOptions) : null);
        rehydrated.SetTownYear( // #827: ausente = nada em série no ano
            node.TryGetPropertyValue("TownYear", out var townYearNode) && townYearNode is not null
                ? townYearNode.Deserialize<List<LivingWorld.Simulation.History.Towns.TownSeries>>(JsonOptions) : null);
        rehydrated.SetCityYears( // #1195: ausente = nenhuma virada anotada ainda
            node.TryGetPropertyValue("CityYears", out var cityYearsNode) && cityYearsNode is not null
                ? cityYearsNode.Deserialize<List<LivingWorld.Simulation.History.Trajectory.CityYear>>(JsonOptions) : null);
        rehydrated.UseCosmos( // #688: ausente = mundo sem cosmos
            node.TryGetPropertyValue("CosmosRules", out var cosmosNode) && cosmosNode is not null
                ? cosmosNode.Deserialize<LivingWorld.Domain.Cosmos.CosmosRules>(JsonOptions) : null);
        rehydrated.RestoreSky( // #688: ausente = o céu ainda não deixou nada
            node.TryGetPropertyValue("Sky", out var skyNode) && skyNode is not null
                ? skyNode.Deserialize<LivingWorld.Simulation.Cosmos.SkyLedger>(JsonOptions) : null);
        rehydrated.RestoreTrades( // #96: ausente = mundo sem ofício próprio
            node.TryGetPropertyValue("Trades", out var tradesNode) && tradesNode is not null
                ? tradesNode.Deserialize<LivingWorld.Domain.Population.Trades.TradeCatalog>(JsonOptions) : null,
            node.TryGetPropertyValue("EmergentTradeRules", out var tradeRulesNode) && tradeRulesNode is not null
                ? tradeRulesNode.Deserialize<LivingWorld.Domain.Population.Trades.EmergentTradeRules>(JsonOptions) : null,
            node.TryGetPropertyValue("TradeBook", out var tradeBookNode) && tradeBookNode is not null
                ? tradeBookNode.Deserialize<LivingWorld.Domain.Population.Trades.TradeBook>(JsonOptions) : null,
            node.TryGetPropertyValue("Denominations", out var denominationsNode) && denominationsNode is not null
                ? denominationsNode.Deserialize<LivingWorld.Domain.Naming.DenominationBook>(JsonOptions) : null,
            node.TryGetPropertyValue("NameLabels", out var nameLabelsNode) && nameLabelsNode is not null
                ? nameLabelsNode.Deserialize<Dictionary<string, LivingWorld.Domain.Naming.NameLabel>>(JsonOptions) : null);
        rehydrated.UseLineages( // #61: ausente = ninguém se separa em linhagens
            node.TryGetPropertyValue("LineageRules", out var lineageRulesNode) && lineageRulesNode is not null
                ? lineageRulesNode.Deserialize<LivingWorld.Domain.Population.Lineages.LineageRules>(JsonOptions) : null,
            node.TryGetPropertyValue("LineageBook", out var lineageBookNode) && lineageBookNode is not null
                ? lineageBookNode.Deserialize<LivingWorld.Domain.Population.Lineages.LineageBook>(JsonOptions) : null);
        rehydrated.UseEmergentNames( // #61: ausente = ninguém dá nome e todo design é novo
            node.TryGetPropertyValue("EmergentNameRules", out var nameRulesNode) && nameRulesNode is not null
                ? nameRulesNode.Deserialize<LivingWorld.Domain.Naming.EmergentNameRules>(JsonOptions) : null,
            node.TryGetPropertyValue("NoveltyRules", out var noveltyNode) && noveltyNode is not null
                ? noveltyNode.Deserialize<LivingWorld.Domain.Invention.NoveltyRules>(JsonOptions) : null);
        rehydrated.RestoreOpeningPass( // #290: ausente = o mundo já andou
            node.TryGetPropertyValue("OpeningPassMs", out var openingNode) && openingNode is not null ? openingNode.Deserialize<long>(JsonOptions) : null);
        rehydrated.NoteStep( // #771: ausente = de hora em hora, ou gravado antes de o mundo guardar isto
            node.TryGetPropertyValue("InFineStep", out var fineNode) && fineNode is not null && fineNode.Deserialize<bool>(JsonOptions));
        rehydrated.RestoreResourceCounters(
            node["ResourceProduced"]?.Deserialize<Dictionary<ResourceType, long>>(JsonOptions),
            node["ResourceConsumed"]?.Deserialize<Dictionary<ResourceType, long>>(JsonOptions));
        if (node["OpenTradeContacts"] is { } contacts)
            rehydrated.PendingTradeContacts.AddRange(contacts.Deserialize<List<LivingWorld.Simulation.Economy.Trade.TradeContact>>(JsonOptions)!);
        if (node["LaborOfDay"] is { } labor)
            LivingWorld.Simulation.Economy.Labor.LaborValueIndex.Restore(rehydrated, labor.Deserialize<LivingWorld.Simulation.Economy.Labor.LaborOfDay>(JsonOptions)!);
        if (node["PotsOfDay"] is { } pots)
            LivingWorld.Simulation.Economy.Supply.WaterFetch.RestorePots(rehydrated, pots.Deserialize<List<PotPair>>(JsonOptions)!);
        if (node["ChosenPowers"] is { } powers)
            rehydrated.RestoreChosenPowers(powers.Deserialize<List<ChosenPower>>(JsonOptions)!);
        if (node["ForesightOfHour"] is { } foresight)
            LivingWorld.Simulation.Extraordinary.Mechanics.ForesightMechanic.Restore(rehydrated, foresight.Deserialize<List<LivingWorld.Simulation.Extraordinary.Mechanics.ForeseenAction>>(JsonOptions)!);
        rehydrated.UsePeriodRules( // #910: ausente = período sem mudança declarada, ou save antigo
            node.TryGetPropertyValue("PeriodRules", out var periodRulesNode) && periodRulesNode is not null
                ? periodRulesNode.Deserialize<List<LivingWorld.Simulation.Periods.PeriodTransformationRule>>(JsonOptions) : null);
        rehydrated.RestoreMultiverse( // #690: ausente = mundo sem multiverso
            node.TryGetPropertyValue("Multiverse", out var multiverseNode) && multiverseNode is not null
                ? multiverseNode.Deserialize<LivingWorld.Simulation.Multiverse.MultiverseState>(JsonOptions) : null);
        rehydrated.RestoreNpcWakes(npcWakes);
        return rehydrated;
    }

    /// <summary>Snapshot anterior ao AD-129 guarda os despertares como <see cref="ScheduledEvent"/> de
    /// <see cref="NpcWakeScheduler.SystemName"/> (payload = id do NPC). Eles viram <see cref="PendingNpcWake"/> com a
    /// mesma sequência (o id do evento) e saem do scheduler; payload ilegível era ignorado ao vencer e é descartado.</summary>
    private static List<ScheduledEvent> ExtractLegacyNpcWakes(List<ScheduledEvent> pendingEvents, List<PendingNpcWake> npcWakes)
    {
        if (!pendingEvents.Exists(static e => e.SystemName == NpcWakeScheduler.SystemName)) return pendingEvents;

        var others = new List<ScheduledEvent>(pendingEvents.Count);
        foreach (var evt in pendingEvents)
        {
            if (evt.SystemName != NpcWakeScheduler.SystemName) others.Add(evt);
            else if (long.TryParse(evt.Payload, out var npcId)) npcWakes.Add(new PendingNpcWake(npcId, evt.TargetMs, evt.Id));
        }
        return others;
    }

    private static JsonObject BuildJson(WorldState world, Func<PropertyInfo, bool> filter)
    {
        var obj = new JsonObject();
        foreach (var prop in Properties)
        {
            if (!filter(prop)) continue;
            var value = prop.GetValue(world);
            if (value is null && OmitsNull(prop)) continue;
            obj[prop.Name] = JsonSerializer.SerializeToNode(value, prop.PropertyType, JsonOptions);
        }
        return obj;
    }

    /// <summary>Propriedade opcional marcada <c>WhenWritingNull</c>: nula, some do snapshot e dos hashes (hash igual ao de antes).</summary>
    internal static bool OmitsNull(PropertyInfo prop) =>
        prop.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>()?.Condition
            == System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;

    /// <summary>Exposto para os testes de cobertura/classificação por reflexão.</summary>
    public static IReadOnlyList<PropertyInfo> ReflectedProperties => Properties;
}
