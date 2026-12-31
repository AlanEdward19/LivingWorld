using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Behavior;

/// <summary>Bloco opcional <c>SelfCare</c> do cenário (<see cref="SelfCareRules"/>): <c>{"SelfCare": {"MealMinutes": 40}}</c>. Ausente = o padrão;
/// <c>"Enabled": false</c> = desligado; campo ausente = o do padrão. Erro cita o campo e recusa.</summary>
public static class SelfCareScenarioBlock
{
    public const string Block = "SelfCare";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<NeedsRules> Apply(JsonObject root, NeedsRules rules)
    {
        if (root[Block] is not { } node) return Result<NeedsRules>.Ok(rules with { SelfCare = SelfCareRules.Default });
        if (node is not JsonObject given) return Result<NeedsRules>.Fail($"{Block}: deve ser um objeto");
        var block = given.DeepClone().AsObject();
        if (block["Enabled"] is { } enabled)
        {
            if (enabled.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return Result<NeedsRules>.Fail($"{Block}.Enabled: deve ser true ou false");
            if (enabled.GetValueKind() == JsonValueKind.False) return Result<NeedsRules>.Ok(rules with { SelfCare = null });
            block.Remove("Enabled");
        }
        SelfCareRules care;
        try { care = block.Deserialize<SelfCareRules>(Options) ?? SelfCareRules.Default; }
        catch (JsonException e) { return Result<NeedsRules>.Fail($"{Block}: {e.Message}"); }
        return care.Problem() is { } error ? Result<NeedsRules>.Fail(error) : Result<NeedsRules>.Ok(rules with { SelfCare = care });
    }
}
