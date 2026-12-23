using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Bloco opcional <c>Kin</c> do cenário/período (#173): <c>{"Kin": {"ServeFromAge": 10, "StepchildrenInherit": true}}</c>.
/// Ausente = o padrão do mundo (parentesco, acolhida e fundação não são de uma época; servir cedo só vale onde o costume do casamento tem
/// serviço, que cada época declara); <c>"Enabled": false</c> = desligado; campo ausente = o do padrão. Erro cita o campo e recusa.</summary>
public static class KinScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<FamilyRules> Apply(string json, FamilyRules rules)
    {
        if (JsonNode.Parse(json)?["Kin"] is not { } node) return Result<FamilyRules>.Ok(rules);
        if (node is not JsonObject block) return Result<FamilyRules>.Fail("Kin: deve ser um objeto");
        block = block.DeepClone().AsObject();
        if (block["Enabled"] is { } enabled)
        {
            if (enabled.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return Result<FamilyRules>.Fail("Kin.Enabled: deve ser true ou false");
            if (enabled.GetValueKind() == JsonValueKind.False) return Result<FamilyRules>.Ok(rules with { Kin = null });
            block.Remove("Enabled");
        }
        KinRules kin;
        try { kin = block.Deserialize<KinRules>(Options) ?? KinRules.Default; }
        catch (JsonException e) { return Result<FamilyRules>.Fail($"Kin: {e.Message}"); }
        return kin.Validate() is { } error ? Result<FamilyRules>.Fail(error) : Result<FamilyRules>.Ok(rules with { Kin = kin });
    }
}
