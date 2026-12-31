using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Presence;

/// <summary>Bloco opcional <c>Presence</c> do cenário (#68): <c>{"Presence": {"Water": {"MaxWalkHours": 2}}}</c>. Ausente = nenhuma
/// mecânica exige encontro; <c>{}</c> dentro de uma mecânica = os números padrão dela. Campo desconhecido ou fora do intervalo recusa o
/// cenário dizendo qual.</summary>
public static class PresenceScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<PresenceRules?> Read(string json)
    {
        if (JsonNode.Parse(json)?["Presence"] is not { } block) return Result<PresenceRules?>.Ok(null);
        PresenceRules? parsed;
        try { parsed = block.Deserialize<PresenceRules>(Options); }
        catch (JsonException e) { return Result<PresenceRules?>.Fail($"Presence: {e.Path}: {e.Message}"); }
        var valid = PresenceRules.Validate(parsed ?? new PresenceRules());
        return valid.IsSuccess ? Result<PresenceRules?>.Ok(valid.Value) : Result<PresenceRules?>.Fail(valid.Error!);
    }
}
