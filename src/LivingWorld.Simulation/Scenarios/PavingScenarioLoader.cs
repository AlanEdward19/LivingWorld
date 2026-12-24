using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco opcional <c>Paving</c> do cenário (quem descobre a técnica de calçar). Ausente = desligado. O bloco <c>Emergence</c> de
/// cenários antigos (#175) só mantém o que ainda existe: ligado, liga a técnica de calçar com os limiares dele; os eixos e o bônus de passo
/// da mobilidade antiga são ignorados.</summary>
public static class PavingScenarioLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<PavingRules> Load(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("corpo vazio");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Result<PavingRules>.Fail($"json: {ex.Message}");
        }

        if (root["Paving"] is { } node)
        {
            if (node is not JsonObject block || block["Enabled"] is not JsonValue on || !on.TryGetValue(out bool _))
                return Result<PavingRules>.Fail("Paving.Enabled: campo obrigatório ausente ou inválido");
            try
            {
                var checkedRules = block.Deserialize<PavingRules>(Options)!.Validate();
                return checkedRules.IsSuccess ? checkedRules : Result<PavingRules>.Fail($"Paving.{checkedRules.Error}");
            }
            catch (JsonException error)
            {
                return Result<PavingRules>.Fail($"Paving{error.Path?.TrimStart('$')}: {error.Message}");
            }
        }
        if (root["Emergence"] is not { } legacy) return Result<PavingRules>.Ok(PavingRules.Disabled);
        return legacy is JsonObject old && LegacyTechnology.PavingOf(old) is { } converted
            ? Result<PavingRules>.Ok(converted)
            : Result<PavingRules>.Fail("Emergence.Enabled: campo obrigatório ausente ou inválido");
    }
}
