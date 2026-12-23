using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>#96: o bloco opcional <c>EmergentTrades</c> do cenário, validado na borda: campo desconhecido, tipo errado ou valor fora do
/// limite recusa o cenário com o caminho do campo. Ausente (ou <c>Enabled: false</c>) = nenhum ofício nasce.</summary>
public static class EmergentTradesBlock
{
    public const string Key = "EmergentTrades";

    private static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static Result<EmergentTradeRules?> Load(string scenarioJson)
    {
        if (JsonNode.Parse(scenarioJson)?[Key] is not { } block) return Result<EmergentTradeRules?>.Ok(null);
        EmergentTradeRules? rules;
        try
        {
            rules = block.Deserialize<EmergentTradeRules>(Json);
        }
        catch (JsonException ex)
        {
            string path = ex.Path is { Length: > 2 } p ? p[1..] : "";
            return Result<EmergentTradeRules?>.Fail($"{Key}{path}: campo desconhecido ou de tipo errado");
        }
        if (rules is not { Enabled: true }) return Result<EmergentTradeRules?>.Ok(null);
        return rules.Validate() is { } error ? Result<EmergentTradeRules?>.Fail($"{Key}.{error}") : Result<EmergentTradeRules?>.Ok(rules);
    }
}
