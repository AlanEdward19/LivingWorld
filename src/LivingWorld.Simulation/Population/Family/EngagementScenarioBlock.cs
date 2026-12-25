using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Bloco opcional <c>Engagement</c> do cenário (#1186): <c>{"Engagement": {"WaitMonths": 6, "Cultures": [{"Culture": 2, "Sacred":
/// 1}]}}</c>. <c>WaitMonths</c> é o centro da faixa (<c>UnionRules.EngagementWaitMonths</c>). Ausente = o padrão, sem gravar nada no mundo;
/// <c>"Enabled": false</c> = todos esperam o mesmo tempo. Validado na carga: erro cita o campo e recusa.</summary>
public static class EngagementScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<FamilyRules> Apply(string json, FamilyRules rules)
    {
        if (JsonNode.Parse(json)?["Engagement"] is not { } node) return Result<FamilyRules>.Ok(rules);
        if (node is not JsonObject block) return Result<FamilyRules>.Fail("Engagement: deve ser um objeto");
        block = block.DeepClone().AsObject();
        if (block["WaitMonths"] is { } wait)
        {
            if (wait.GetValueKind() != JsonValueKind.Number || !wait.AsValue().TryGetValue(out int months) || months is < 0 or > 240)
                return Result<FamilyRules>.Fail("Engagement.WaitMonths: deve ser inteiro em [0,240]");
            rules = rules with { Unions = rules.Unions with { EngagementWaitMonthsValue = months } };
            block.Remove("WaitMonths");
        }
        EngagementRules engagement;
        try { engagement = block.Deserialize<EngagementRules>(Options)!; }
        catch (JsonException e) { return Result<FamilyRules>.Fail($"Engagement: {e.Message}"); }
        return engagement.Validate() is { } error ? Result<FamilyRules>.Fail(error) : Result<FamilyRules>.Ok(rules with { Engagement = engagement });
    }
}
