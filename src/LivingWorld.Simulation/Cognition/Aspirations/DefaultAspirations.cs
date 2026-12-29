using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Cognition.Aspirations;

/// <summary>#148: as aspirações como dado: a leitura do bloco <c>Aspirations</c> do cenário e o catálogo dos mundos do menu
/// (<c>scenarios/catalog/default-aspirations.json</c>, embutido).</summary>
public static class DefaultAspirations
{
    public const string CatalogName = "default-aspirations";
    public const string Block = "Aspirations";

    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    /// <summary>O bloco do cenário, validado na borda: o erro nomeia o campo.</summary>
    public static Result<AspirationCatalog> Parse(JsonNode? node)
    {
        try
        {
            return node is JsonObject && node.Deserialize<AspirationCatalog>(Strict) is { } catalog
                ? catalog.Validate()
                : Result<AspirationCatalog>.Fail($"{Block}: tem de ser um objeto com Types");
        }
        catch (JsonException error)
        {
            return Result<AspirationCatalog>.Fail($"{Block}{error.Path?.TrimStart('$')}: {error.Message}");
        }
    }

    /// <summary>Acrescenta o bloco ao JSON do período que não tem o seu.</summary>
    public static void AddTo(JsonObject root)
    {
        if (!root.ContainsKey(Block)) root[Block] = Embedded().DeepClone();
    }

    /// <summary>As mesmas regras com o catálogo dos mundos do menu (o mundo de código não tem JSON onde declará-lo).</summary>
    public static NeedsRules ApplyTo(NeedsRules rules)
    {
        var parsed = Parse(Embedded());
        return parsed.IsSuccess ? rules with { Aspirations = parsed.Value } : throw new InvalidOperationException(parsed.Error);
    }

    private static JsonNode Embedded() => HomeLifeLoader.Embedded(CatalogName)?[Block]
        ?? throw new InvalidOperationException($"catálogo padrão '{CatalogName}' não está embutido");
}
