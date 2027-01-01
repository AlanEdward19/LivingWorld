using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs.Presentation;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Population;

namespace LivingWorld.Api.Creator;

/// <summary>#46: o que dá para conferir de um modelo antes de ele entrar num mundo, com as mesmas regras da carga do cenário. O que depende do mundo
/// (profissão, móvel, lote) é conferido quando o mundo é criado.</summary>
public static class CreatorBlocks
{
    public const string Family = "family", Plan = "plan", Power = "power", Building = "building", Magic = "magic";
    public static readonly IReadOnlyList<string> Kinds = [Family, Plan, Power, Building, Magic];
    public const int MaxBlockLength = 64 * 1024;
    public const int MaxPowerEffects = 16;
    private const int MaxAgeYears = 1000; // a idade máxima é do mundo; aqui, só o absurdo não passa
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
            Magic => LivingWorld.Simulation.Packs.Arcana.ArcanaOptions.ErrorOf(body), // #1371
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

    /// <summary>Passa pelo leitor das famílias do cenário. O que só o mundo sabe (se o ofício, o poder e a vila existem lá) vale como o bloco diz.</summary>
    private static string? FamilyError(JsonObject body)
    {
        const string At = "AuthoredHouseholds[0].";
        var people = (body["Members"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var trades = people.Select(p => p["ProfessionId"] is JsonValue v && v.TryGetValue(out int id) ? id : (int?)null).OfType<int>().ToHashSet();
        var powers = people.SelectMany(p => p["Powers"] as JsonArray ?? []).Select(p => p is JsonValue v && v.TryGetValue(out string? id) ? id : null).OfType<string>().ToHashSet();
        string[] places = body["Settlement"] is JsonValue s && s.TryGetValue(out string? place) ? [place] : [];
        try
        {
            var root = new JsonObject { ["AuthoredHouseholds"] = new JsonArray(body.DeepClone()) };
            var read = AuthoredHouseholdsLoader.Load(root, new PopulationCatalog([], trades, []), MaxAgeYears, places, appearanceEnabled: true, powerIds: powers);
            return read.Error is { } error ? error.Replace(At, "", StringComparison.Ordinal) : null;
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException)
        {
            return "Members: há um campo com o tipo errado (texto onde vai número, ou o contrário)"; // o leitor do cenário lança com o tipo trocado
        }
    }

    /// <summary>O poder é um item de <c>Extraordinary.Descriptors</c>: passa pelo leitor do cenário, que recusa token que nenhuma mecânica aceita e genética inválida.</summary>
    internal static string? PowerError(JsonObject body)
    {
        if (body["Mode"] is JsonValue mode && mode.TryGetValue(out string? when) && when == "Triggered")
            return "Mode: nada no mundo dispara um poder 'Triggered', então ele nunca agiria; use Active (a pessoa usa) ou Passive (age sozinho)";
        if (body["Effects"] is JsonArray { Count: > MaxPowerEffects }) return $"Effects: no máximo {MaxPowerEffects} efeitos num poder";
        var root = new JsonObject { ["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(body.DeepClone()) } };
        return ExtraordinaryScenarioLoader.Load(root.ToJsonString()).Error ?? PresentationLoader.Load(root).Error;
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

        // os mesmos leitores do cenário; móvel e cômodo que o catálogo padrão não tem valem como o bloco diz (o mundo confere o dele)
        const string Id = "100";
        var root = new JsonObject { ["Descriptors"] = new JsonObject { ["LocationType"] = new JsonArray(new JsonObject { ["Id"] = 100, ["Name"] = text }) } };
        if (PeriodDescriptorsLoader.Load(root.ToJsonString()).Error is { } named) return named.Replace("Descriptors.LocationType[].", "", StringComparison.Ordinal);
        DefaultObjects.AddTo(root);
        Declare(root["Objects"]!.AsArray(), body["Furnishings"]!.AsArray());
        Declare(root["Rooms"]!["kinds"]!.AsArray(), body["Rooms"]!.AsArray());
        root["Furnishings"]![Id] = body["Furnishings"]!.DeepClone();
        root["Rooms"]!["plans"]![Id] = body["Rooms"]!.DeepClone();
        if (ObjectCatalogScenarioLoader.Load(root).Error is { } catalog)
            return catalog.Replace($"Rooms.plans.{Id}", "Rooms", StringComparison.Ordinal).Replace($"Furnishings.{Id}", "Furnishings", StringComparison.Ordinal);
        if (!body.ContainsKey("Recipe")) return null;
        return body["Recipe"] is JsonObject recipe ? EconomyScenarioLoader.LoadRecipe("Recipe", recipe).Error : "Recipe: precisa ser um objeto, como os de Recipes do cenário";
    }

    private static void Declare(JsonArray known, JsonArray names)
    {
        foreach (string name in names.Select(n => n!.GetValue<string>()).Distinct())
        {
            if (known.Any(k => (string?)k!["id"] == name)) continue;
            var copy = known[0]!.DeepClone();
            copy["id"] = name;
            known.Add(copy);
        }
    }
}
