using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention.Haul</c> do cenário (#179). Campo desconhecido, de tipo errado ou fora da faixa é erro que cita o campo;
/// bloco ausente = regra desligada; sem o bloco <c>Cargo</c> não vale.</summary>
internal static class HaulRulesReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static Result<HaulRules?> Read(JsonNode? node, bool cargo)
    {
        if (node is null) return Result<HaulRules?>.Ok(null);
        if (!cargo) return Result<HaulRules?>.Fail("Invention.Haul: pede o bloco Invention.Cargo");
        HaulRules? haul;
        try
        {
            haul = node.Deserialize<HaulRules>(Options);
        }
        catch (JsonException error)
        {
            return Result<HaulRules?>.Fail($"Invention.Haul{error.Path?.TrimStart('$')}: {error.Message}");
        }
        return haul?.Validate() is { } invalid ? Result<HaulRules?>.Fail($"Invention.{invalid}") : Result<HaulRules?>.Ok(haul);
    }
}
