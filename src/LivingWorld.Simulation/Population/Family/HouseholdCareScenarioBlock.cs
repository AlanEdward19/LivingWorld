using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Bloco opcional <c>HouseholdCare</c> do cenário/período (#151): <c>{"HouseholdCare": {"ConfinementDays": 30}}</c> troca os
/// campos dados e deixa os outros no padrão pré-industrial; <c>{"HouseholdCare": {"Enabled": false}}</c> desliga. Ausente = o padrão. Campo
/// desconhecido ou fora de faixa recusa o cenário, com o nome do campo.</summary>
public static class HouseholdCareScenarioBlock
{
    private const string Block = "HouseholdCare";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<FamilyRules> Apply(string json, FamilyRules rules)
    {
        if (JsonNode.Parse(json)?[Block] is not { } node) return Result<FamilyRules>.Ok(rules);
        if (node is not JsonObject given) return Result<FamilyRules>.Fail($"{Block}: deve ser um objeto");
        var fields = given.DeepClone().AsObject();
        try
        {
            bool enabled = fields["Enabled"]?.GetValue<bool>() ?? true;
            fields.Remove("Enabled");
            var care = fields.Deserialize<HouseholdCareRules>(Options)!;
            if (care.Validate() is { } error) return Result<FamilyRules>.Fail(error);
            return Result<FamilyRules>.Ok(rules with { Care = enabled ? care : null });
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return Result<FamilyRules>.Fail($"{Block}: {e.Message}");
        }
    }
}
