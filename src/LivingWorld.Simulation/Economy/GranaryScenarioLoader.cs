using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Economy;

/// <summary>Bloco opcional <c>Granary</c> do cenário JSON (#167): ausente ou com <c>Enabled</c> falso, o celeiro acumula, como antes. Campo que faltar
/// vale o padrão; campo desconhecido, tipo errado e faixa são erro com o nome do campo.</summary>
public static class GranaryScenarioLoader
{
    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public static Result<GranaryRules?> Load(string json)
    {
        var root = JsonNode.Parse(json);
        if (root?["Granary"] is not { } node) return Result<GranaryRules?>.Ok(null);
        if (node is not JsonObject given) return Fail("Granary: objeto inválido");
        if (given["Enabled"] is not JsonValue flag || !flag.TryGetValue(out bool enabled)) return Fail("Granary.Enabled: campo obrigatório ausente ou inválido");
        var block = given.DeepClone().AsObject();
        block.Remove("Enabled");
        GranaryRules rules;
        try { rules = block.Deserialize<GranaryRules>(Strict)!; }
        catch (JsonException ex) { return Fail($"Granary{ex.Path?.TrimStart('$')}: campo desconhecido ou valor inválido"); }
        if (rules.Problem() is { } problem) return Fail("Granary." + problem);
        if (enabled && root["CropYear"]?["Enabled"]?.GetValue<bool>() == false) return Fail("Granary.Enabled: precisa do ano agrícola (CropYear)");
        return Result<GranaryRules?>.Ok(enabled ? rules : null);

        static Result<GranaryRules?> Fail(string error) => Result<GranaryRules?>.Fail(error);
    }
}
