using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Simulation.Periods;

/// <summary>Definição completa de período validada: agrega o resultado de todos os
/// loaders de cenário existentes + <see cref="PeriodDynamicsData"/>. É o que
/// <c>ScenarioLoaderV2</c> e a rota de cadastro consomem — nunca constrói mundo
/// parcial: ou tudo valida, ou <see cref="PeriodDefinitionValidator.Validate"/> falha.</summary>
public sealed record PeriodDefinition(
    WorldMap Map,
    PopulationScenarioData Population,
    BehaviorScenarioData Behavior,
    EconomyScenarioData Economy,
    CityScenarioData City,
    PeriodDynamicsData Dynamics,
    PeriodDescriptors Descriptors,
    ResourceCatalog ResourceCatalog,
    IReadOnlyList<ProcessRecipe> ProcessRecipes,
    ExtraordinaryScenarioData Extraordinary,
    LivingWorld.Domain.Emergence.EmergenceRules Emergence,
    LivingWorld.Domain.Ontogeny.OntogenyRules Ontogeny,
    LivingWorld.Domain.Population.AppearanceRules? Appearance = null,
    LivingWorld.Domain.Objects.ObjectCatalog? Objects = null,
    LivingWorld.Domain.Health.DiseaseRules? Disease = null,
    LivingWorld.Domain.Climate.ClimateRules? Climate = null,
    LivingWorld.Domain.Crime.TheftRules? Theft = null,
    LivingWorld.Domain.Crime.CrimeRules? Crime = null,
    LivingWorld.Simulation.Packs.Presentation.WorldPresentation? Presentation = null,
    LivingWorld.Domain.Population.Trades.EmergentTradeRules? EmergentTrades = null,
    LivingWorld.Domain.Naming.EmergentNameRules? EmergentNames = null,
    LivingWorld.Domain.Invention.NoveltyRules? Novelty = null,
    LivingWorld.Domain.Population.Lineages.LineageRules? Lineages = null);

/// <summary>Orquestra a validação de um <c>periodDefinition</c>: encadeia
/// <see cref="MapScenarioLoader"/>, <see cref="PopulationScenarioLoader"/>,
/// <see cref="BehaviorScenarioLoader"/>, <see cref="EconomyScenarioLoader"/>,
/// <see cref="CityScenarioLoader"/>, <see cref="PeriodDynamicsLoader"/> e <see
/// cref="PeriodDescriptorsLoader"/> — cada um já valida sua própria forma — e então checa
/// referências cruzadas entre <see cref="PeriodDynamicsData"/> e o
/// <see cref="PopulationCatalog"/> resolvido (id de profissão citado num viés, ou
/// toda <c>SourceProfessionIds</c> de uma regra de transformação, precisa existir no catálogo do
/// período — <c>TargetProfessionIds</c> fica de fora dessa checagem de propósito:
/// o alvo de Emerge/Merge/Split pode ser justamente uma profissão que ainda não existe).
/// Falha em qualquer etapa interrompe a cadeia — nunca produz uma <see cref="PeriodDefinition"/>
/// parcial.</summary>
public static class PeriodDefinitionValidator
{
    public static Result<PeriodDefinition> Validate(string json)
    {
        var mapResult = MapScenarioLoader.Load(json);
        if (!mapResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(mapResult.Error!);

        var populationResult = PopulationScenarioLoader.Load(json);
        if (!populationResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(populationResult.Error!);

        var behaviorResult = BehaviorScenarioLoader.Load(json);
        if (!behaviorResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(behaviorResult.Error!);

        var economyResult = EconomyScenarioLoader.Load(json);
        if (!economyResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(economyResult.Error!);

        var cityResult = CityScenarioLoader.Load(json, mapResult.Value!.Width, mapResult.Value!.Height);
        if (!cityResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(cityResult.Error!);

        var dynamicsResult = PeriodDynamicsLoader.Load(json);
        if (!dynamicsResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(dynamicsResult.Error!);

        var descriptorsResult = PeriodDescriptorsLoader.Load(json);
        if (!descriptorsResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(descriptorsResult.Error!);

        var resourcesResult = ResourceProcessCatalogLoader.Load(json);
        if (!resourcesResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(resourcesResult.Error!);

        var extraordinaryResult = ExtraordinaryScenarioLoader.Load(json);
        if (!extraordinaryResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(extraordinaryResult.Error!);

        var emergenceResult = LivingWorld.Simulation.Emergence.EmergenceScenarioLoader.Load(json);
        if (!emergenceResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(emergenceResult.Error!);

        var ontogenyResult = LivingWorld.Simulation.Ontogeny.OntogenyScenarioLoader.Load(json);
        if (!ontogenyResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(ontogenyResult.Error!);

        var appearanceResult = ParseAppearance(json);
        if (!appearanceResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(appearanceResult.Error!);

        var objectsResult = LivingWorld.Simulation.Objects.ObjectCatalogScenarioLoader.Load(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject());
        if (!objectsResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(objectsResult.Error!);

        if (objectsResult.Value?.Social is { } social) // #305: a interação que usa um dom cita um poder do cenário
            foreach (var interaction in social.Interactions)
                if (interaction.Gift is { } gift && extraordinaryResult.Value!.Descriptors.All(d => d.Id != gift.Power))
                    return Result<PeriodDefinition>.Fail($"Social.interactions[{interaction.Id}].gift.power: poder ausente em Extraordinary.Descriptors[]: {gift.Power}");

        var diseaseResult = LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadDisease(json);
        if (!diseaseResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(diseaseResult.Error!);
        var climateResult = LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadClimate(json);
        if (!climateResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(climateResult.Error!);
        var theftResult = LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadTheft(json);
        if (!theftResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(theftResult.Error!);
        var crimeResult = LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadCrime(json);
        if (!crimeResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(crimeResult.Error!);

        var presentationResult = LivingWorld.Simulation.Packs.Presentation.PresentationLoader.Load(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject()); // #106: efeitos e formas, com ou sem pacote
        if (!presentationResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(presentationResult.Error!);

        var emergentTrades = LivingWorld.Simulation.Population.Trades.EmergentTradesBlock.Load(json); // #96
        if (!emergentTrades.IsSuccess)
            return Result<PeriodDefinition>.Fail(emergentTrades.Error!);

        var emergentNames = LivingWorld.Simulation.Naming.NamingBlocks.LoadNames(json); // #61
        if (!emergentNames.IsSuccess)
            return Result<PeriodDefinition>.Fail(emergentNames.Error!);
        var novelty = LivingWorld.Simulation.Naming.NamingBlocks.LoadNovelty(json);
        if (!novelty.IsSuccess)
            return Result<PeriodDefinition>.Fail(novelty.Error!);
        var lineages = LivingWorld.Simulation.Naming.NamingBlocks.LoadLineages(json);
        if (!lineages.IsSuccess)
            return Result<PeriodDefinition>.Fail(lineages.Error!);

        var population = populationResult.Value!;
        var dynamics = dynamicsResult.Value!;

        var referenceError = ValidateProfessionReferences(population.Catalog, dynamics);
        if (referenceError is not null)
            return Result<PeriodDefinition>.Fail(referenceError);

        return Result<PeriodDefinition>.Ok(new PeriodDefinition(
            mapResult.Value!, population, behaviorResult.Value!, economyResult.Value!, cityResult.Value!, dynamics,
            descriptorsResult.Value!, resourcesResult.Value!.Catalog, resourcesResult.Value!.Recipes,
            extraordinaryResult.Value!, emergenceResult.Value!, ontogenyResult.Value!, appearanceResult.Value, objectsResult.Value,
            diseaseResult.Value, climateResult.Value, theftResult.Value, crimeResult.Value, presentationResult.Value, emergentTrades.Value,
            emergentNames.Value, novelty.Value, lineages.Value));
    }

    private static Result<LivingWorld.Domain.Population.AppearanceRules?> ParseAppearance(string json) =>
        LivingWorld.Simulation.Population.AppearanceScenarioLoader.Load(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject());

    private static string? ValidateProfessionReferences(PopulationCatalog catalog, PeriodDynamicsData dynamics)
    {
        foreach (var bias in dynamics.ProfessionBiases)
            if (!catalog.IsValidProfession(new ProfessionType(bias.ProfessionId)))
                return $"Dynamics.ProfessionBiases[]: ProfessionId {bias.ProfessionId} não existe em ProfessionIds";

        if (dynamics.OwnTrades()?.Validate() is { } tradeError) return tradeError; // #96

        // Só SourceProfessionIds precisa já existir no catálogo — o destino de
        // Emerge/Merge/Split é o ponto de virar profissão nova (ou reaproveitar uma já existente),
        // exigir que já exista tornaria "Emerge" sem sentido (o alvo já estaria disponível pro
        // sorteio antes da regra disparar).
        foreach (var rule in dynamics.TransformationRules)
            foreach (var professionId in rule.SourceProfessionIds)
                if (!catalog.IsValidProfession(new ProfessionType(professionId)))
                    return $"Dynamics.TransformationRules[]: ProfessionId {professionId} não existe em ProfessionIds";

        return null;
    }
}
