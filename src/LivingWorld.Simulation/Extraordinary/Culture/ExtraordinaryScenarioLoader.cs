using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>Valida o bloco extraordinário antes de qualquer estado runtime existir.</summary>
public static class ExtraordinaryScenarioLoader
{
    public static Result<ExtraordinaryScenarioData> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new System.Text.Json.JsonException("corpo vazio");
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return Result<ExtraordinaryScenarioData>.Fail($"json: {ex.Message}");
        }

        AddCatalogs(root);
        if (root["Extraordinary"] is null)
            return Result<ExtraordinaryScenarioData>.Ok(ExtraordinaryScenarioData.Disabled);
        if (root["Extraordinary"] is not JsonObject block)
            return Result<ExtraordinaryScenarioData>.Fail("Extraordinary: objeto inválido");
        if (!TryBool(block, "Enabled", out bool enabled))
            return Result<ExtraordinaryScenarioData>.Fail("Extraordinary.Enabled: campo obrigatório ausente ou inválido");
        if (block["Descriptors"] is not JsonArray descriptorsNode)
            return Result<ExtraordinaryScenarioData>.Fail("Extraordinary.Descriptors: campo obrigatório ausente ou inválido");
        double prevalence = 0;
        if (block["Prevalence"] is not null
            && (!TryDouble(block, "Prevalence", out prevalence) || prevalence is < 0 or > 1))
            return Result<ExtraordinaryScenarioData>.Fail(
                "Extraordinary.Prevalence: deve estar em [0,1]");

        var descriptors = new List<PowerDescriptor>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in descriptorsNode)
        {
            if (node is not JsonObject item)
                return Fail("Extraordinary.Descriptors: item inválido");

            var parsed = ParseDescriptor(item);
            if (!parsed.IsSuccess)
                return Result<ExtraordinaryScenarioData>.Fail(parsed.Error!);
            if (!ids.Add(parsed.Value!.Id))
                return Fail($"Extraordinary.Descriptors[].Id: duplicado '{parsed.Value.Id}'");
            descriptors.Add(parsed.Value);
        }
        var linked = PowerRealtimeLoader.CheckLinks(descriptors);
        if (!linked.IsSuccess) return Fail(linked.Error!);
        if (prevalence > 0 && descriptors.Count == 0)
            return Result<ExtraordinaryScenarioData>.Fail(
                "Extraordinary.Prevalence: exige ao menos um descritor");

        var culturalResponses = ParseCulturalResponses(block);
        if (!culturalResponses.IsSuccess)
            return Result<ExtraordinaryScenarioData>.Fail(culturalResponses.Error!);

        var genetics = PowerGeneticsLoader.Load(block, descriptorsNode); // AD-156: opcional
        if (!genetics.IsSuccess)
            return Result<ExtraordinaryScenarioData>.Fail(genetics.Error!);

        AfterlifeRules? afterlife = null; // #217: opcional
        if (block.ContainsKey("Afterlife"))
        {
            var parsed = AfterlifeRulesLoader.Load(block["Afterlife"]);
            if (!parsed.IsSuccess) return Result<ExtraordinaryScenarioData>.Fail(parsed.Error!);
            afterlife = parsed.Value;
        }

        var origins = PowerOriginLoader.Load(block, descriptors); // ADR-0073: opcional
        if (!origins.IsSuccess) return Fail(origins.Error!);
        var suns = PowerSunLoader.CheckLinks(descriptors, origins.Value); // #1156
        if (!suns.IsSuccess) return Fail(suns.Error!);
        var conduct = PowerConductLoader.Load(block); // #825: opcional
        if (!conduct.IsSuccess) return Fail(conduct.Error!);
        var study = PowerStudyLoader.Load(block, descriptors, origins.Value); // #1371: opcional
        if (!study.IsSuccess) return Fail(study.Error!);

        var mastery = PowerMasteryLoader.Load(block); // #1444: opcional
        if (!mastery.IsSuccess) return Fail(mastery.Error!);

        return Result<ExtraordinaryScenarioData>.Ok(
            new ExtraordinaryScenarioData(enabled, descriptors, culturalResponses.Value, prevalence, genetics.Value) { Origins = origins.Value, Afterlife = afterlife, Conduct = conduct.Value, Mastery = mastery.Value, Study = study.Value });
    }

    /// <summary>#305: o bloco <c>Extraordinary</c> dos catálogos embutidos que o cenário estende (<c>CatalogExtends</c>): sem bloco próprio, vale o do catálogo; com ele, entram os poderes que ele ainda não tem, pelo id
    /// (com a genética de cada um), e as respostas das culturas a manifestações que ele não trata. O resto (ligado ou não, prevalência, genética geral) é sempre do cenário. Nome desconhecido é erro de quem lê os catálogos.</summary>
    private static void AddCatalogs(JsonObject root)
    {
        if (root["CatalogExtends"] is not JsonArray names) return;
        foreach (var name in names)
            if (name is JsonValue v && v.TryGetValue(out string? id) && LivingWorld.Simulation.Objects.HomeLifeLoader.Embedded(id) is { } catalog) AddCatalog(root, catalog);
    }

    /// <summary>O bloco de um catálogo, somado ao do cenário (<see cref="AddCatalogs"/>); também quando os catálogos entram no JSON de uma vez (os pacotes).</summary>
    internal static void AddCatalog(JsonObject root, JsonObject catalog)
    {
        if (catalog["Extraordinary"] is not JsonObject extra) return;
        if (root["Extraordinary"] is null) root["Extraordinary"] = extra.DeepClone();
        else if (root["Extraordinary"] is JsonObject own)
        {
            Append(own, extra, "Descriptors", item => item["Id"]?.ToString());
            Append(own, extra, "CulturalResponses", item => $"{item["CultureId"]}|{item["Manifestation"]}");
        }

        static void Append(JsonObject own, JsonObject extra, string key, Func<JsonObject, string?> idOf)
        {
            if (extra[key] is not JsonArray more) return;
            if (own[key] is null) { own[key] = more.DeepClone(); return; }
            if (own[key] is not JsonArray list) return; // o erro é de quem valida
            var have = list.OfType<JsonObject>().Select(idOf).ToHashSet();
            foreach (var item in more.OfType<JsonObject>())
                if (have.Add(idOf(item))) list.Add(item.DeepClone());
        }
    }

    private static Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>> ParseCulturalResponses(JsonObject block)
    {
        if (block["CulturalResponses"] is null)
            return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Ok([]);
        if (block["CulturalResponses"] is not JsonArray array)
            return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail(
                "Extraordinary.CulturalResponses: array inválido");

        var responses = new List<ExtraordinaryCulturalResponseRule>();
        foreach (var node in array)
        {
            if (node is not JsonObject item || item["CultureId"] is not JsonValue cultureValue
                || !cultureValue.TryGetValue<int>(out int cultureId) || cultureId < 0)
                return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail(
                    "Extraordinary.CulturalResponses[].CultureId: deve ser não negativo");
            var manifestation = RequiredNestedText(item, "CulturalResponses", "Manifestation");
            if (!manifestation.IsSuccess)
                return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail(manifestation.Error!);
            var response = RequiredNestedText(item, "CulturalResponses", "Response");
            if (!response.IsSuccess)
                return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail(response.Error!);
            string? reaction = null;
            if (item["Reaction"] is { } reactionNode)
            {
                if (reactionNode is not JsonValue reactionValue || !reactionValue.TryGetValue(out reaction))
                    return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail("Extraordinary.CulturalResponses[].Reaction: texto inválido");
                if (Realtime.PowerFormTokens.Reaction(reaction) is { IsSuccess: false, Error: var why })
                    return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Fail($"Extraordinary.CulturalResponses[].Reaction: {why}");
            }
            responses.Add(new ExtraordinaryCulturalResponseRule(cultureId, manifestation.Value!, response.Value!) { Reaction = reaction });
        }
        return Result<IReadOnlyList<ExtraordinaryCulturalResponseRule>>.Ok(responses);
    }

    private static Result<PowerDescriptor> ParseDescriptor(JsonObject item)
    {
        var id = RequiredText(item, "Id");
        if (!id.IsSuccess) return Result<PowerDescriptor>.Fail(id.Error!);
        var source = RequiredText(item, "Source");
        if (!source.IsSuccess) return Result<PowerDescriptor>.Fail(source.Error!);
        var effects = TextList(item, "Effects", required: true);
        if (!effects.IsSuccess) return Result<PowerDescriptor>.Fail(effects.Error!);
        if (effects.Value!.Any(effect => !IsDeclarableToken(effect)))
            return Result<PowerDescriptor>.Fail(
                "Extraordinary.Descriptors[].Effects: token vazio ou inválido");
        if (SoulMechanic.CompositionError(effects.Value!) is { } composition)
            return Result<PowerDescriptor>.Fail($"Extraordinary.Descriptors[{id.Value}].Effects: {composition}");
        var mode = RequiredText(item, "Mode");
        if (!mode.IsSuccess) return Result<PowerDescriptor>.Fail(mode.Error!);
        if (mode.Value is not ("Passive" or "Active" or "Triggered" or "Conditional"))
            return Result<PowerDescriptor>.Fail(
                "Extraordinary.Descriptors[].Mode: use Passive, Active, Triggered ou Conditional");
        var reliability = RequiredText(item, "Reliability");
        if (!reliability.IsSuccess) return Result<PowerDescriptor>.Fail(reliability.Error!);
        if (reliability.Value is not ("Guaranteed" or "ResolutionCheck"))
            return Result<PowerDescriptor>.Fail(
                "Extraordinary.Descriptors[].Reliability: use Guaranteed ou ResolutionCheck");

        var costs = TextList(item, "Costs");
        var failures = TextList(item, "FailureModes");
        var vulnerabilities = TextList(item, "IntrinsicVulnerabilities");
        var manifestations = TextList(item, "Manifestations");
        var acquisitions = TextList(item, "AcquisitionRules");
        foreach (var list in new[] { costs, failures, vulnerabilities, manifestations, acquisitions })
            if (!list.IsSuccess) return Result<PowerDescriptor>.Fail(list.Error!);

        if (failures.Value!.Count > 0 && reliability.Value != "ResolutionCheck")
            return Result<PowerDescriptor>.Fail(
                "Extraordinary.Descriptors[].FailureModes: exige Reliability 'ResolutionCheck'");

        var appearance = ParseAppearance(item);
        if (!appearance.IsSuccess) return Result<PowerDescriptor>.Fail(appearance.Error!);
        var need = ParseNeedSubstitution(item);
        if (!need.IsSuccess) return Result<PowerDescriptor>.Fail(need.Error!);
        double senescence = 1;
        if (item["SenescenceRateMultiplier"] is not null
            && (!TryDouble(item, "SenescenceRateMultiplier", out senescence) || senescence < 0))
            return Result<PowerDescriptor>.Fail(
                "Extraordinary.Descriptors[].SenescenceRateMultiplier: deve ser não negativo");
        string? manifestationCondition = null;
        if (item["ManifestationCondition"] is not null)
        {
            var condition = RequiredText(item, "ManifestationCondition");
            if (!condition.IsSuccess) return Result<PowerDescriptor>.Fail(condition.Error!);
            manifestationCondition = condition.Value;
        }

        var knownEffects = ValidateTokens(id.Value!, "Effects", effects.Value!, ExtraordinaryMechanicKind.Effect);
        if (!knownEffects.IsSuccess) return Result<PowerDescriptor>.Fail(knownEffects.Error!);
        var knownCosts = ValidateTokens(id.Value!, "Costs", costs.Value!, ExtraordinaryMechanicKind.Cost);
        if (!knownCosts.IsSuccess) return Result<PowerDescriptor>.Fail(knownCosts.Error!);

        var willed = PowerRealtimeLoader.CheckMode(id.Value!, mode.Value!, effects.Value!);
        if (!willed.IsSuccess) return Result<PowerDescriptor>.Fail(willed.Error!);
        var realtime = PowerRealtimeLoader.Load(item, id.Value!); // ADR-0073: Energy, Forms, Cast, Name e Toll (#1158), opcionais
        if (!realtime.IsSuccess) return Result<PowerDescriptor>.Fail(realtime.Error!);
        var (energy, forms, cast, name, toll, breath) = realtime.Value;

        return Result<PowerDescriptor>.Ok(new PowerDescriptor(
            id.Value!, source.Value!, effects.Value!, mode.Value!, costs.Value!, reliability.Value!,
            failures.Value, vulnerabilities.Value!, manifestations.Value!, acquisitions.Value!,
            appearance.Value, need.Value, senescence, manifestationCondition,
            Energy: energy, Forms: forms, Cast: cast, Name: name, Toll: toll, Breath: breath));
    }

    private static Result<ExtraordinaryAppearanceDescriptor?> ParseAppearance(JsonObject item)
    {
        if (item["Appearance"] is null)
            return Result<ExtraordinaryAppearanceDescriptor?>.Ok(null);
        if (item["Appearance"] is not JsonObject appearance
            || !TryDouble(appearance, "ScaleMultiplier", out double scale) || scale <= 0)
            return Result<ExtraordinaryAppearanceDescriptor?>.Fail(
                "Extraordinary.Descriptors[].Appearance.ScaleMultiplier: deve ser positivo");
        string skinTint = OptionalText(appearance, "SkinTint");
        string movementTrail = OptionalText(appearance, "MovementTrail");
        return Result<ExtraordinaryAppearanceDescriptor?>.Ok(
            new ExtraordinaryAppearanceDescriptor(scale, skinTint, movementTrail));
    }

    private static Result<NeedSubstitutionDescriptor?> ParseNeedSubstitution(JsonObject item)
    {
        if (item["NeedSubstitution"] is null)
            return Result<NeedSubstitutionDescriptor?>.Ok(null);
        if (item["NeedSubstitution"] is not JsonObject need)
            return Result<NeedSubstitutionDescriptor?>.Fail(
                "Extraordinary.Descriptors[].NeedSubstitution: objeto inválido");
        var replaces = RequiredNestedText(need, "NeedSubstitution", "ReplacesNeed");
        if (!replaces.IsSuccess) return Result<NeedSubstitutionDescriptor?>.Fail(replaces.Error!);
        if (!TryInt(need, "ResourceId", out int resourceId) || resourceId < 0)
            return Result<NeedSubstitutionDescriptor?>.Fail(
                "Extraordinary.Descriptors[].NeedSubstitution.ResourceId: deve ser não negativo");
        if (!TryLong(need, "UnitsPerUse", out long units) || units <= 0)
            return Result<NeedSubstitutionDescriptor?>.Fail(
                "Extraordinary.Descriptors[].NeedSubstitution.UnitsPerUse: deve ser positivo");
        return Result<NeedSubstitutionDescriptor?>.Ok(
            new NeedSubstitutionDescriptor(replaces.Value!, new ResourceType(resourceId), units));
    }

    private static Result<string> RequiredText(JsonObject item, string field)
    {
        string prefix = $"Extraordinary.Descriptors[].{field}";
        if (item[field] is not JsonValue value || !value.TryGetValue<string>(out var text))
            return Result<string>.Fail($"{prefix}: campo obrigatório ausente ou inválido");
        if (string.IsNullOrWhiteSpace(text))
            return Result<string>.Fail($"{prefix}: valor obrigatório vazio");
        return Result<string>.Ok(text);
    }

    private static Result<string> RequiredNestedText(JsonObject item, string parent, string field)
    {
        if (item[field] is not JsonValue value || !value.TryGetValue<string>(out var text))
            return Result<string>.Fail(
                $"Extraordinary.Descriptors[].{parent}.{field}: campo obrigatório ausente ou inválido");
        if (string.IsNullOrWhiteSpace(text))
            return Result<string>.Fail($"Extraordinary.Descriptors[].{parent}.{field}: valor obrigatório vazio");
        return Result<string>.Ok(text);
    }

    private static string OptionalText(JsonObject item, string field) =>
        item[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private static Result<IReadOnlyList<string>> TextList(JsonObject item, string field, bool required = false)
    {
        string prefix = $"Extraordinary.Descriptors[].{field}";
        if (item[field] is null && !required)
            return Result<IReadOnlyList<string>>.Ok([]);
        if (item[field] is not JsonArray array || required && array.Count == 0)
            return Result<IReadOnlyList<string>>.Fail($"{prefix}: campo obrigatório ausente ou inválido");

        var values = new List<string>();
        foreach (var node in array)
        {
            if (node is not JsonValue value || !value.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text))
                return Result<IReadOnlyList<string>>.Fail($"{prefix}: item vazio ou inválido");
            values.Add(text);
        }
        return Result<IReadOnlyList<string>>.Ok(values);
    }

    /// <summary>
    /// Token de efeito/custo é dado de cenário (<c>mecânica.chave[:args]</c>). Além de não vazio, precisa
    /// ser aceito por alguma mecânica registrada (<see cref="ExtraordinaryPrimitiveCatalog"/>): o erro
    /// aparece na carga, citando descritor e token, e não só na invocação.
    /// </summary>
    private static Result<string> ValidateTokens(
        string descriptorId, string field, IReadOnlyList<string> tokens, ExtraordinaryMechanicKind kind)
    {
        foreach (var token in tokens)
        {
            var checkedToken = ExtraordinaryPrimitiveCatalog.Validate(
                ExtraordinaryMechanicRegistry.Default, token, kind);
            if (!checkedToken.IsSuccess)
                return Result<string>.Fail(
                    $"Extraordinary.Descriptors[{descriptorId}].{field}: {checkedToken.Error}");
        }
        return Result<string>.Ok(descriptorId);
    }

    private static bool IsDeclarableToken(string effect) =>
        !string.IsNullOrWhiteSpace(effect);

    private static bool TryBool(JsonObject node, string field, out bool value)
    {
        value = false;
        return node[field] is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }

    private static bool TryDouble(JsonObject node, string field, out double value)
    {
        value = 0;
        return node[field] is JsonValue jsonValue && jsonValue.TryGetValue(out value)
            && !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private static bool TryInt(JsonObject node, string field, out int value)
    {
        value = 0;
        return node[field] is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }

    private static bool TryLong(JsonObject node, string field, out long value)
    {
        value = 0;
        return node[field] is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }

    private static Result<ExtraordinaryScenarioData> Fail(string error) =>
        Result<ExtraordinaryScenarioData>.Fail(error);
}
