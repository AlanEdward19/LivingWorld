using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention.Air</c> do cenário (#178). Campo desconhecido, de tipo errado ou fora da faixa é erro que cita o campo;
/// bloco ausente = regra desligada.</summary>
internal static class AirRulesReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static Result<AirRules?> Read(JsonNode? node, InventionRules rules)
    {
        if (node is null) return Result<AirRules?>.Ok(null);
        AirRules? air;
        try
        {
            air = node.Deserialize<AirRules>(Options);
        }
        catch (JsonException error)
        {
            return Result<AirRules?>.Fail($"Invention.Air{error.Path?.TrimStart('$')}: {error.Message}");
        }
        return air?.Validate(rules) is { } invalid ? Result<AirRules?>.Fail($"Invention.{invalid}") : Result<AirRules?>.Ok(air);
    }
}
