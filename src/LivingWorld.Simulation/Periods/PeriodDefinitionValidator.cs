using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;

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
    LivingWorld.Simulation.Packs.Presentation.WorldPresentation? Presentation = null)
{
    /// <summary>#162: as regras sem bloco próprio no cenário (família, corpo, história, água…), já com o bloco <c>Rules</c> por cima.</summary>
    public required ScenarioWorldRules Rules { get; init; }
}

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
    public static Result<PeriodDefinition> Validate(string json) => Validate(json, null);

    /// <param name="codeRules">Regras prontas em código no lugar do bloco <c>Rules</c> (só o teste de paridade usa).</param>
    internal static Result<PeriodDefinition> Validate(string json, ScenarioRules? codeRules)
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

        var population = populationResult.Value!;
        var dynamics = dynamicsResult.Value!;

        var referenceError = ValidateProfessionReferences(population.Catalog, dynamics);
        if (referenceError is not null)
            return Result<PeriodDefinition>.Fail(referenceError);

        // #162: o bloco Rules vale por cima dos blocos próprios
        var given = codeRules is null ? ScenarioRules.Load(json) : Result<ScenarioRules>.Ok(codeRules);
        if (!given.IsSuccess)
            return Result<PeriodDefinition>.Fail(given.Error!);
        var rules = given.Value!;
        var demography = rules.Over(nameof(WorldState.PopulationRules), population.Rules);
        var behavior = behaviorResult.Value!;
        var economy = economyResult.Value!;
        var city = cityResult.Value!;
        // #910: as mudanças do período; as de Rules.Period passam pela mesma conferência das do bloco Dynamics
        if (rules.Over(nameof(WorldState.PeriodRules), dynamics.TransformationRules) is var changes && !ReferenceEquals(changes, dynamics.TransformationRules) && rules.Error is null)
        {
            dynamics = dynamics with { TransformationRules = changes };
            if ((PeriodDynamicsLoader.WrongRule(changes) ?? ValidateProfessionReferences(population.Catalog, dynamics)) is { } wrongChange)
                return Result<PeriodDefinition>.Fail(wrongChange.Replace("Dynamics.TransformationRules", "Rules.Period", StringComparison.Ordinal));
        }

        var definition = new PeriodDefinition(
            mapResult.Value!, population with { Rules = demography, LifeTable = demography.LifeTable },
            behavior with { NeedsRules = rules.Over(nameof(WorldState.NeedsRules), behavior.NeedsRules) }, economy with { Rules = rules.Over(nameof(WorldState.EconomyRules), economy.Rules) },
            city with { Rules = rules.Over(nameof(WorldState.CityRules), city.Rules) }, dynamics,
            descriptorsResult.Value!, resourcesResult.Value!.Catalog, resourcesResult.Value!.Recipes,
            extraordinaryResult.Value!, rules.Over(nameof(WorldState.EmergenceRules), emergenceResult.Value!), rules.Over(nameof(WorldState.OntogenyRules), ontogenyResult.Value!),
            rules.Over(nameof(WorldState.AppearanceRules), appearanceResult.Value), objectsResult.Value,
            rules.Over(nameof(WorldState.DiseaseRules), diseaseResult.Value!), rules.Over(nameof(WorldState.ClimateRules), climateResult.Value!), rules.Over(nameof(WorldState.TheftRules), theftResult.Value!),
            rules.Over(nameof(WorldState.CrimeRules), crimeResult.Value, offBy: "Crime"), presentationResult.Value)
        { Rules = null! };
        if (rules.Error is { } wrong)
            return Result<PeriodDefinition>.Fail(wrong);
        var rest = ScenarioWorldRules.Load(json, rules, definition.Disease);
        return rest.IsSuccess ? Result<PeriodDefinition>.Ok(definition with { Rules = rest.Value! }) : Result<PeriodDefinition>.Fail(rest.Error!);
    }

    private static Result<LivingWorld.Domain.Population.AppearanceRules?> ParseAppearance(string json) =>
        LivingWorld.Simulation.Population.AppearanceScenarioLoader.Load(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject());

    private static string? ValidateProfessionReferences(PopulationCatalog catalog, PeriodDynamicsData dynamics)
    {
        foreach (var bias in dynamics.ProfessionBiases)
            if (!catalog.IsValidProfession(new ProfessionType(bias.ProfessionId)))
                return $"Dynamics.ProfessionBiases[]: ProfessionId {bias.ProfessionId} não existe em ProfessionIds";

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
