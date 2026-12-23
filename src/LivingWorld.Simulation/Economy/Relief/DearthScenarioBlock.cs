using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Economy.Relief;

/// <summary>Bloco opcional <c>Dearth</c> do cenário (#191): <c>{"Dearth": {"Kitchen": {}, "Theft": {"WorthDays": 5}}}</c>. Ausente = o mundo de
/// antes; <c>{}</c> numa parte = os números padrão dela. Campo desconhecido ou fora do intervalo recusa o cenário dizendo qual.</summary>
public static class DearthScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<DearthRules?> Read(string json)
    {
        if (JsonNode.Parse(json)?["Dearth"] is not { } block) return Result<DearthRules?>.Ok(null);
        DearthRules? parsed;
        try { parsed = block.Deserialize<DearthRules>(Options); }
        catch (JsonException e) { return Result<DearthRules?>.Fail($"Dearth: {e.Path}: {e.Message}"); }
        var valid = DearthRules.Validate(parsed ?? new DearthRules());
        return valid.IsSuccess ? Result<DearthRules?>.Ok(valid.Value) : Result<DearthRules?>.Fail(valid.Error!);
    }
}
