using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Lê o bloco <c>Invention.Cargo</c> do cenário (#176). Campo desconhecido, de tipo errado ou fora da faixa é erro que cita o
/// campo; bloco ausente = regra desligada.</summary>
internal static class CargoRulesReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static Result<CargoRules?> Read(JsonNode? node)
    {
        if (node is null) return Result<CargoRules?>.Ok(null);
        CargoRules? cargo;
        try
        {
            cargo = node.Deserialize<CargoRules>(Options);
        }
        catch (JsonException error)
        {
            return Result<CargoRules?>.Fail($"Invention.Cargo{error.Path?.TrimStart('$')}: {error.Message}");
        }
        return cargo?.Validate(ScenarioRunner.DefaultInventionRules) is { } invalid
            ? Result<CargoRules?>.Fail($"Invention.{invalid}")
            : Result<CargoRules?>.Ok(cargo);
    }
}
