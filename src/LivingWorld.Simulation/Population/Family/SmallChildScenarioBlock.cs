using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Bloco opcional <c>SmallChild</c> do cenário (#201): <c>{"SmallChild": {"UntilAgeYears": 6}}</c>. Ausente = o padrão do mundo;
/// <c>"Enabled": false</c> = desligado; campo ausente = o do padrão. Erro cita o campo e recusa.</summary>
public static class SmallChildScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<FamilyRules> Apply(string json, FamilyRules rules)
    {
        if (JsonNode.Parse(json)?["SmallChild"] is not { } node) return Result<FamilyRules>.Ok(rules);
        if (node is not JsonObject block) return Result<FamilyRules>.Fail("SmallChild: deve ser um objeto");
        block = block.DeepClone().AsObject();
        if (block["Enabled"] is { } enabled)
        {
            if (enabled.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return Result<FamilyRules>.Fail("SmallChild.Enabled: deve ser true ou false");
            if (enabled.GetValueKind() == JsonValueKind.False) return Result<FamilyRules>.Ok(rules with { SmallChild = null });
            block.Remove("Enabled");
        }
        SmallChildRules small;
        try { small = block.Deserialize<SmallChildRules>(Options) ?? SmallChildRules.Default; }
        catch (JsonException e) { return Result<FamilyRules>.Fail($"SmallChild: {e.Message}"); }
        return small.Validate() is { } error ? Result<FamilyRules>.Fail(error) : Result<FamilyRules>.Ok(rules with { SmallChild = small });
    }
}
