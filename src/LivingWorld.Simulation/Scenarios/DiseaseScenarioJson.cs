using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>O bloco <c>Disease</c> do cenário por inteiro (#166): todo campo das regras e do perfil tem o nome da propriedade em C#, e o
/// que falta fica no padrão da regra. <see cref="Write"/> escreve o bloco que <see cref="Load"/> lê de volta igual. O mesmo formato de
/// perfil vale na intervenção do console. Campo desconhecido ou fora da faixa falha apontando o caminho.</summary>
public static class DiseaseScenarioJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static JsonObject Write(DiseaseRules rules) => JsonSerializer.SerializeToNode(rules, Options)!.AsObject();

    public static Result<DiseaseRules> Load(JsonObject block, bool enabled)
    {
        // o que não vem no bloco fica como no mundo sem doença; assim o JSON antigo, de cinco campos, carrega igual
        var merged = Write(DiseaseRules.Disabled);
        foreach (var (key, value) in block)
        {
            if (!TryName(merged, typeof(DiseaseRules), key, out string name)) return Fail($"Disease.{key}: campo desconhecido");
            merged[name] = value?.DeepClone();
        }

        var profiles = new JsonArray();
        if (merged["Diseases"] is not JsonArray list) return Fail("Disease.Diseases: lista inválida");
        foreach (var node in list)
        {
            if (Required(node) is { } missing) return Fail($"Disease.Diseases[]: {missing}");
            profiles.Add(node!.DeepClone());
        }

        merged["Diseases"] = profiles;
        if (!Read<DiseaseRules>(merged, "Disease", out var rules, out var error)) return Fail(error);
        rules = rules with { Enabled = enabled };

        if (rules.OutbreakPopulationThreshold < 1) return Fail("Disease.OutbreakPopulationThreshold: deve ser >= 1");
        foreach (var (name, value, max) in new[]
        {
            (nameof(rules.OutbreakDailyChance), rules.OutbreakDailyChance, 1.0), (nameof(rules.BedriddenVisitFactor), rules.BedriddenVisitFactor, 1.0),
            (nameof(rules.CareWorkShare), rules.CareWorkShare, 1.0), (nameof(rules.CareLevel), rules.CareLevel, 1.0),
            (nameof(rules.CaregiverExposureMultiplier), rules.CaregiverExposureMultiplier, 100.0),
            (nameof(rules.UncaredLethalityMultiplier), rules.UncaredLethalityMultiplier, 100.0),
            (nameof(rules.CommunityContactsPerDay), rules.CommunityContactsPerDay, 1000.0), (nameof(rules.WorkCrewSize), rules.WorkCrewSize, 1000.0),
            (nameof(rules.CaregiverMinAgeYears), rules.CaregiverMinAgeYears, 120.0),
        })
            if (!(value >= 0 && value <= max)) return Fail($"Disease.{name}: fora de [0,{max.ToString(System.Globalization.CultureInfo.InvariantCulture)}]");
        if (DiseaseProfileCheck.Curve(nameof(rules.BaselineShareByAge), rules.BaselineShareByAge, 1) is { } share) return Fail($"Disease.{share}");

        var seen = new HashSet<int>();
        foreach (var profile in rules.Diseases)
        {
            if (DiseaseProfileCheck.Validate(profile) is { } wrong) return Fail($"Disease.Diseases[{profile.Id}].{wrong}");
            if (!seen.Add(profile.Id)) return Fail($"Disease.Diseases: id {profile.Id} duplicado");
            if (profile.Id < 0) return Fail($"Disease.Diseases[{profile.Id}].Id: não pode ser negativo");
        }

        if (rules.Evolution?.Validate() is { } evolution) return Fail($"Disease.Evolution.{evolution}");
        for (int i = 0; i < (rules.Introductions?.Count ?? 0); i++)
        {
            var introduction = rules.Introductions![i];
            string? wrong = introduction is null ? "item inválido" : introduction.Validate();
            if (wrong is null && introduction!.Profile is { } profile && DiseaseProfileCheck.Validate(profile) is { } bad) wrong = $"Profile.{bad}";
            if (wrong is null && introduction!.DiseaseId is { } id && !seen.Contains(id)) wrong = $"DiseaseId: a doença {id} não está em Diseases";
            if (wrong is not null) return Fail($"Disease.Introductions[{i}].{wrong}");
        }

        if (enabled && rules.Diseases.Count == 0 && rules.Introductions is not { Count: > 0 })
            return Fail("Disease.Diseases: ligado exige ao menos uma doença");
        return Result<DiseaseRules>.Ok(rules);
    }

    /// <summary>O pedido de intervenção do console, no formato do bloco <c>Introductions</c>.</summary>
    public static Result<DiseaseIntroduction> LoadIntroduction(JsonObject body)
    {
        if (body.FirstOrDefault(p => p.Key.Equals("Profile", StringComparison.OrdinalIgnoreCase)).Value is { } profile && Required(profile, needsId: false) is { } missing)
            return Result<DiseaseIntroduction>.Fail($"Profile: {missing}");
        return Read<DiseaseIntroduction>(body, "corpo", out var request, out var error)
            ? Result<DiseaseIntroduction>.Ok(request) : Result<DiseaseIntroduction>.Fail(error);
    }

    private static string? Required(JsonNode? node, bool needsId = true)
    {
        string[] fields = ["ContagionPerContactDay", "Lethality", "DurationDays", "ImmunityDays"];
        if (node is JsonObject o && fields.Concat(needsId ? ["Id"] : Array.Empty<string>())
                .All(f => o.Any(p => p.Key.Equals(f, StringComparison.OrdinalIgnoreCase) && p.Value is JsonValue v && v.GetValueKind() == JsonValueKind.Number)))
            return null;
        return $"precisa de {(needsId ? "Id, " : "")}ContagionPerContactDay, Lethality, DurationDays e ImmunityDays";
    }

    private static bool TryName(JsonObject known, Type type, string key, out string name)
    {
        name = type.GetProperties().Select(p => p.Name).FirstOrDefault(p => p.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? "";
        return name.Length > 0 || known.ContainsKey(key);
    }

    private static bool Read<T>(JsonObject node, string root, out T value, out string error) where T : class
    {
        value = null!;
        error = "";
        try
        {
            if (node.Deserialize<T>(Options) is { } read) { value = read; return true; }
            error = $"{root}: bloco inválido";
        }
        catch (JsonException e)
        {
            string path = e.Path is { Length: > 1 } p ? $"{root}{p[1..]}" : root;
            error = $"{path}: campo desconhecido ou valor inválido";
        }

        return false;
    }

    private static Result<DiseaseRules> Fail(string error) => Result<DiseaseRules>.Fail(error);
}
