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
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Population.Trades;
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
    LivingWorld.Domain.Cities.PavingRules Paving,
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
    LivingWorld.Domain.Population.Lineages.LineageRules? Lineages = null,
    LivingWorld.Domain.Hearth.HearthRules? Hearth = null,
    LivingWorld.Simulation.Wildlife.WildlifeScenario? Wildlife = null)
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
    /// <param name="ground">O mapa deste mesmo cenário, já lido: quem soma pacotes confere o cenário a cada um, e o chão não muda entre eles.</param>
    internal static Result<PeriodDefinition> Validate(string json, ScenarioRules? codeRules, WorldMap? ground = null)
    {
        if (LivingWorld.Simulation.Scenarios.Epochs.Missing(json) is { } incomplete)
            return Result<PeriodDefinition>.Fail(incomplete); // #183: o período que se diz inteiro e não é

        var mapResult = ground is null ? MapScenarioLoader.Load(json) : Result<WorldMap>.Ok(ground);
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

        var pavingResult = LivingWorld.Simulation.Scenarios.PavingScenarioLoader.Load(json);
        if (!pavingResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(pavingResult.Error!);

        var knownResult = LivingWorld.Simulation.Emergence.KnownTechnologies.Load(json, pavingResult.Value!);
        if (!knownResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(knownResult.Error!);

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
        var hearthResult = LivingWorld.Simulation.Hearth.HearthScenarioLoader.Load(json, economyResult.Value!); // #189
        if (!hearthResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(hearthResult.Error!);
        var wildlifeResult = LivingWorld.Simulation.Wildlife.WildlifeScenarioLoader.Load(json, economyResult.Value!); // #167
        if (!wildlifeResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(wildlifeResult.Error!);

        var granaryResult = LivingWorld.Simulation.Economy.GranaryScenarioLoader.Load(json); // #167
        if (!granaryResult.IsSuccess)
            return Result<PeriodDefinition>.Fail(granaryResult.Error!);

        var emergentTrades = EmergentTradesBlock.Load(json); // #96
        if (!emergentTrades.IsSuccess)
            return Result<PeriodDefinition>.Fail(emergentTrades.Error!);

        var emergentNames = NamingBlocks.LoadNames(json); // #61
        if (!emergentNames.IsSuccess)
            return Result<PeriodDefinition>.Fail(emergentNames.Error!);
        var novelty = NamingBlocks.LoadNovelty(json);
        if (!novelty.IsSuccess)
            return Result<PeriodDefinition>.Fail(novelty.Error!);
        var lineages = NamingBlocks.LoadLineages(json);
        if (!lineages.IsSuccess)
            return Result<PeriodDefinition>.Fail(lineages.Error!);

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
            PowerMasteryLoader.ForNewWorld(extraordinaryResult.Value!), rules.Over(nameof(WorldState.PavingRules), pavingResult.Value!), rules.Over(nameof(WorldState.OntogenyRules), ontogenyResult.Value!),
            rules.Over(nameof(WorldState.AppearanceRules), appearanceResult.Value), objectsResult.Value,
            rules.Over(nameof(WorldState.DiseaseRules), diseaseResult.Value!), rules.Over(nameof(WorldState.ClimateRules), climateResult.Value!), rules.Over(nameof(WorldState.TheftRules), theftResult.Value!),
            rules.Over(nameof(WorldState.CrimeRules), crimeResult.Value, offBy: "Crime"), presentationResult.Value,
            Live(rules.Over(nameof(WorldState.EmergentTradeRules), emergentTrades.Value, offBy: Given(EmergentTradesBlock.Key)), r => r.Enabled), // #96
            Live(rules.Over(nameof(WorldState.EmergentNameRules), emergentNames.Value, offBy: Given(NamingBlocks.Names)), r => r.Enabled), // #61
            Live(rules.Over(nameof(WorldState.NoveltyRules), novelty.Value, offBy: Given(NamingBlocks.Novelty)), r => r.Enabled),
            Live(rules.Over(nameof(WorldState.LineageRules), lineages.Value, offBy: Given(NamingBlocks.Lineages)), r => r.Enabled),
            Live(rules.Over(nameof(WorldState.HearthRules), hearthResult.Value, offBy: Given("Hearth")), r => r.Enabled), // #189
            Live(rules.Over(nameof(WorldState.WildlifeRules), wildlifeResult.Value?.Rules, offBy: Given("Wildlife")), r => r.Enabled) is { } wild // #167
                ? new LivingWorld.Simulation.Wildlife.WildlifeScenario(wild, wildlifeResult.Value?.Life) : null)
        { Rules = null! };
        if (rules.Error is { } wrong)
            return Result<PeriodDefinition>.Fail(wrong);
        var rest = ScenarioWorldRules.Load(json, rules, definition.Disease, population.Catalog, definition.Map.Catalog, definition.Wildlife, granaryResult.Value);
        if (!rest.IsSuccess)
            return Result<PeriodDefinition>.Fail(rest.Error!);
        // #1338: o que Rules mudou na lareira, na fauna ou na economia passa pelos mesmos cruzamentos do bloco próprio
        var crossed = (definition.Hearth is { } hearth ? LivingWorld.Simulation.Hearth.HearthScenarioLoader.Clash(hearth, definition.Economy) : null)
            ?? (definition.Wildlife is { } fauna ? LivingWorld.Simulation.Wildlife.WildlifeScenarioLoader.Clash(fauna.Rules, rest.Value!.AnimalSpecies, definition.Economy) : null);
        return crossed is null ? Result<PeriodDefinition>.Ok(definition with { Rules = rest.Value! }) : Result<PeriodDefinition>.Fail(crossed);

        // o bloco próprio, se o cenário o traz: com ele presente, a regra nula foi desligada de propósito
        string? Given(string block) => System.Text.Json.Nodes.JsonNode.Parse(json)![block] is null ? null : block;
    }

    /// <summary>Declarada com <c>Enabled: false</c>, a regra é a ausente, como no bloco próprio dela.</summary>
    private static T? Live<T>(T? rules, Func<T, bool> enabled) where T : class => rules is not null && enabled(rules) ? rules : null;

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
