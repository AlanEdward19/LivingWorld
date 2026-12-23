using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History;

namespace LivingWorld.Simulation.Cities.Pool;

/// <summary>Bloco opcional <c>PoolLife</c> do cenário (#212): <c>{"PoolLife": {"Families": {}, "Memories": {"MinAgeYears": 5}}}</c>. Ausente = o
/// mundo de antes; <c>{}</c> numa parte = os números padrão dela. Campo desconhecido ou errado recusa o cenário dizendo qual.</summary>
public static class PoolLifeScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<PoolLifeRules?> Read(string json)
    {
        if (JsonNode.Parse(json)?["PoolLife"] is not { } block) return Result<PoolLifeRules?>.Ok(null);
        PoolLifeRules? parsed;
        try { parsed = block.Deserialize<PoolLifeRules>(Options); }
        catch (JsonException e) { return Result<PoolLifeRules?>.Fail($"PoolLife: {e.Path}: {e.Message}"); }
        var valid = PoolLifeRules.Validate(parsed ?? new PoolLifeRules());
        return valid.IsSuccess ? Result<PoolLifeRules?>.Ok(valid.Value) : Result<PoolLifeRules?>.Fail(valid.Error!);
    }

    /// <summary>O erro do primeiro acontecimento cujo tipo o registro histórico deste mundo nunca guarda (ninguém lembraria dele); nulo = todos entram.</summary>
    public static string? NeverRecorded(PoolLifeRules? rules, HistoryRules history)
    {
        if (rules?.Memories is not { } memories || !history.Enabled) return null;
        for (int i = 0; i < memories.Events.Count; i++)
            if (!SignificanceCalculator.CanMeetThreshold(Enum.Parse<WorldEventKind>(memories.Events[i].Kind), history))
                return $"PoolLife.Memories.Events[{i}].Kind: '{memories.Events[i].Kind}' não entra no registro histórico deste mundo";
        return null;
    }
}
