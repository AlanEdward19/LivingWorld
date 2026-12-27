using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>O bloco opcional <c>Extraordinary.Afterlife</c> (#217): campo omitido herda o padrão de <see cref="AfterlifeRules"/>, campo
/// desconhecido ou fora do intervalo é recusado citando o campo.</summary>
internal static class AfterlifeRulesLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<AfterlifeRules> Load(JsonNode? node)
    {
        if (node is not JsonObject) return Result<AfterlifeRules>.Fail("Extraordinary.Afterlife: objeto inválido");
        try
        {
            var rules = node.Deserialize<AfterlifeRules>(Options)!;
            var valid = rules.Validate();
            return valid.IsSuccess ? Result<AfterlifeRules>.Ok(rules) : Result<AfterlifeRules>.Fail(valid.Error!);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return Result<AfterlifeRules>.Fail($"Extraordinary.Afterlife: {ex.Message}");
        }
    }
}
