using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#688: o bloco opcional <c>Cosmos</c> do cenário, validado na borda. Campo desconhecido, tipo errado ou valor fora do limite
/// recusa o cenário com o caminho do campo. Ausente (ou <c>Enabled: false</c>) = mundo sem cosmos.</summary>
public static class CosmosScenarioBlock
{
    public const string Key = "Cosmos";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Result<CosmosRules?> Load(string scenarioJson) => Load(JsonNode.Parse(scenarioJson)?[Key]);

    public static Result<CosmosRules?> Load(JsonNode? block)
    {
        if (block is null) return Result<CosmosRules?>.Ok(null);
        CosmosRules? rules;
        try
        {
            rules = block.Deserialize<CosmosRules>(Json);
        }
        catch (JsonException ex)
        {
            string path = ex.Path is { Length: > 2 } p ? p[2..] : "";
            return Result<CosmosRules?>.Fail($"{Key}{(path.Length > 0 ? "." + path : "")}: campo desconhecido ou de tipo errado");
        }
        if (rules is not { Enabled: true }) return Result<CosmosRules?>.Ok(null);
        if (MissingPart(rules) is { } missing) return Result<CosmosRules?>.Fail($"{Key}.{missing}: não pode ser nulo");
        return CosmosValidation.Validate(rules) is { } error ? Result<CosmosRules?>.Fail($"{Key}.{error}") : Result<CosmosRules?>.Ok(rules);
    }

    /// <summary>Um <c>null</c> explícito onde o bloco exige um objeto ou uma lista (o desserializador o aceita).</summary>
    private static string? MissingPart(object part, int depth = 0)
    {
        foreach (var property in part.GetType().GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (property.GetIndexParameters().Length > 0 || property.PropertyType.IsValueType) continue;
            var value = property.GetValue(part);
            if (value is null)
            {
                if (new System.Reflection.NullabilityInfoContext().Create(property).ReadState == System.Reflection.NullabilityState.NotNull) return property.Name;
                continue;
            }
            if (value is string || depth > 6) continue;
            if (value is System.Collections.IEnumerable list)
            {
                int i = 0;
                foreach (var item in list)
                {
                    if (item is null) return $"{property.Name}[{i}]";
                    if (!item.GetType().IsValueType && item is not string && MissingPart(item, depth + 1) is { } inside) return $"{property.Name}[{i}].{inside}";
                    i++;
                }
            }
            else if (MissingPart(value, depth + 1) is { } nested) return $"{property.Name}.{nested}";
        }
        return null;
    }
}
