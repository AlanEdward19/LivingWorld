using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Api.Creator;

/// <summary>#46: o que dá para conferir de um modelo antes de ele entrar num mundo, com as mesmas regras da carga do cenário. O que depende do mundo
/// (profissão, móvel, lote) é conferido quando o mundo é criado.</summary>
public static class CreatorBlocks
{
    public const string Family = "family", Plan = "plan", Power = "power", Building = "building";
    public static readonly IReadOnlyList<string> Kinds = [Family, Plan, Power, Building];
    public const int MaxBlockLength = 64 * 1024;
    private static readonly JsonDocumentOptions NoRepeats = new() { AllowDuplicateProperties = false };

    /// <summary>Por que o bloco não serve (ou nulo); o erro diz o campo.</summary>
    public static string? ErrorOf(string kind, string? block)
    {
        if (string.IsNullOrWhiteSpace(block)) return "Block: obrigatório";
        if (block.Length > MaxBlockLength) return $"Block: no máximo {MaxBlockLength / 1024} KB";
        JsonObject? body;
        try { body = JsonNode.Parse(block, documentOptions: NoRepeats) as JsonObject; }
        catch (JsonException) { body = null; }
        if (body is null) return "Block: precisa ser um objeto JSON, sem campo repetido";
        return kind switch
        {
            Plan => DrawnPlanRules.Read(body, "Plan").Error,
            Family => FamilyError(body),
            Power => PowerError(body),
            Building => BuildingError(body),
            _ => $"Kind: use {string.Join(", ", Kinds)}",
        };
    }

    /// <summary>A conferência do editor: <see cref="ErrorOf"/> e, com o rascunho do mundo, a planta contra o catálogo de objetos dele.</summary>
    public static CheckBlockResponse Check(string kind, string? block, string? scenarioJson)
    {
        if (ErrorOf(kind, block) is { } error) return new CheckBlockResponse(error);
        if (kind != Plan || string.IsNullOrWhiteSpace(scenarioJson)) return new CheckBlockResponse(null);
        JsonObject? root;
        try { root = JsonNode.Parse(scenarioJson) as JsonObject; }
        catch (JsonException) { root = null; }
        if (root is null) return new CheckBlockResponse("ScenarioJson: precisa ser o cenário em JSON");
        if (HomeLifeLoader.Extend(root) is { IsSuccess: false } extended) return new CheckBlockResponse(extended.Error);
        var catalog = ObjectCatalogScenarioLoader.Load(root);
        if (!catalog.IsSuccess) return new CheckBlockResponse(catalog.Error);
        var plan = DrawnPlanRules.Read(JsonNode.Parse(block!), "Plan").Value!;
        if (DrawnPlanRules.InteriorError(plan, catalog.Value) is { } interior) return new CheckBlockResponse($"Plan.{interior}");
        var (beds, posts, points) = DrawnPlanRules.CountsOf(plan, catalog.Value);
        return new CheckBlockResponse(null, beds, posts, points);
    }

    private static string? FamilyError(JsonObject body)
    {
        if (body["Members"] is not JsonArray { Count: > 0 } members) return "Members: a família precisa de ao menos uma pessoa";
        for (int i = 0; i < members.Count; i++)
            if (members[i] is not JsonObject person || person["Name"] is not JsonValue name || !name.TryGetValue(out string? text) || string.IsNullOrWhiteSpace(text))
                return $"Members[{i}].Name: obrigatório";
        return DrawnPlanRules.Read(body["Plan"], "Plan").Error;
    }

    /// <summary>O poder é um item de <c>Extraordinary.Descriptors</c>: passa pelo leitor do cenário, que recusa token que nenhuma mecânica aceita e genética inválida.</summary>
    private static string? PowerError(JsonObject body)
    {
        var root = new JsonObject { ["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(body.DeepClone()) } };
        return ExtraordinaryScenarioLoader.Load(root.ToJsonString()).Error;
    }

    /// <summary>Um tipo de prédio é o que o cenário já diz de um tipo de local: o nome, a mobília, os cômodos e o que ele produz.</summary>
    private static string? BuildingError(JsonObject body)
    {
        foreach (var (key, _) in body)
            if (key is not ("Name" or "Furnishings" or "Rooms" or "Recipe")) return $"{key}: campo desconhecido (um tipo de prédio tem Name, Furnishings, Rooms e Recipe)";
        if (body["Name"] is not JsonValue name || !name.TryGetValue(out string? text) || string.IsNullOrWhiteSpace(text)) return "Name: obrigatório";
        foreach (var field in new[] { "Furnishings", "Rooms" })
            if (body[field] is not JsonArray list || list.Any(x => x is not JsonValue v || !v.TryGetValue(out string? id) || string.IsNullOrWhiteSpace(id)))
                return $"{field}: lista de nomes do catálogo";
        if (body.ContainsKey("Recipe") && body["Recipe"] is not JsonObject) return "Recipe: precisa ser um objeto, como os de Recipes do cenário";
        return null;
    }
}
