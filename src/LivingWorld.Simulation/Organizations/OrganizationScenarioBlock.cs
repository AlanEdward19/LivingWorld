using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Organizations;

/// <summary>Bloco opcional <c>Organizations</c> do cenário (#116): <c>{}</c> liga o preset medieval (a guilda); <c>Types</c> declara os
/// tipos do mundo. Ausente ou <c>"Enabled": false</c>, o mundo é o de antes. Campo desconhecido, regra de sucessão que não existe e
/// faixa inválida recusam o cenário, citando o campo.</summary>
public static class OrganizationScenarioBlock
{
    public const string BlockName = "Organizations";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>O bloco lido; <see cref="Rules"/> nulo = organizações desligadas.</summary>
    public sealed record Block(OrganizationRules? Rules);

    public static Result<Block> Read(string json)
    {
        if (JsonNode.Parse(json)?[BlockName] is not { } node) return Result<Block>.Ok(new Block(null));
        if (node is not JsonObject) return Result<Block>.Fail($"{BlockName}: deve ser um objeto");
        OrganizationRules? rules;
        try { rules = node.Deserialize<OrganizationRules>(Options); }
        catch (JsonException e) { return Result<Block>.Fail($"{BlockName}: {e.Message}"); }
        if (rules is not { Enabled: true }) return Result<Block>.Ok(new Block(null));
        if (rules.Types is null || rules.Types.Any(t => t?.Professions is null))
            return Result<Block>.Fail($"{BlockName}.Types: lista nula (omita o campo para usar a do preset)");
        return rules.Validate() is { } error ? Result<Block>.Fail($"{BlockName}.{error}") : Result<Block>.Ok(new Block(rules));
    }
}
