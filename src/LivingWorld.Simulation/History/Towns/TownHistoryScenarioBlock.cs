using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Simulation.History.Towns;

/// <summary>Bloco opcional <c>TownHistory</c> do cenário (#827): <c>{"TownHistory": {"Events": [{"Milestone": "famine", "Weight": 0.75, "MinPerYear": 3,
/// "MinShare": 0.02}]}}</c>. Ausente = a cidade não conta o que viveu; <c>{}</c> = os números padrão. Campo desconhecido, marco que não existe ou número
/// fora da faixa recusa o cenário dizendo qual.</summary>
public static class TownHistoryScenarioBlock
{
    public const string Key = "TownHistory";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<TownHistoryRules?> Read(string json)
    {
        if (JsonNode.Parse(json)?[Key] is not { } block) return Result<TownHistoryRules?>.Ok(null);
        TownHistoryRules rules;
        try { rules = block.Deserialize<TownHistoryRules>(Options)!; }
        catch (JsonException e) { return Result<TownHistoryRules?>.Fail($"{Key}: {e.Path}: {e.Message}"); }
        if (block["Memory"] is null && block.AsObject().All(f => !f.Key.Equals("Memory", StringComparison.OrdinalIgnoreCase))) rules = rules with { Memory = new() }; // #987: `"Memory": null` desliga
        if (rules.Problem() is { } wrong) return Result<TownHistoryRules?>.Fail($"{Key}.{wrong}");
        for (int i = 0; i < rules.Events.Count; i++)
            if (!SocietyMilestones.Names.Contains(rules.Events[i].Milestone))
                return Result<TownHistoryRules?>.Fail($"{Key}.Events[{i}].Milestone: '{rules.Events[i].Milestone}' não existe; use {string.Join(", ", SocietyMilestones.Names)}");
        return Result<TownHistoryRules?>.Ok(rules);
    }
}
