using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>#183: um bloco de regra do cenário escrito por cima do padrão do motor. O que o bloco diz troca o valor do padrão (objeto dentro de
/// objeto, campo a campo; lista e número, inteiros); o que ele não diz fica como estava. No período que se declara inteiro (<see cref="Epochs"/>), campo que a
/// regra não tem recusa o cenário: um número declarado que ninguém lê seria uma promessa falsa. Nos outros ele é ignorado, como sempre foi (o período
/// gravado antes continua abrindo).</summary>
internal static class RuleBlock
{
    private static readonly JsonSerializerOptions Lenient = new() { Converters = { new JsonStringEnumConverter() } };

    private static readonly JsonSerializerOptions Strict = new(Lenient) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>A regra de <paramref name="key"/>: o padrão se o cenário não traz o bloco.</summary>
    public static Result<T> Over<T>(JsonNode? root, string key, T standard) where T : class
    {
        if (root?[key] is not { } node) return Result<T>.Ok(standard);
        if (node is not JsonObject block) return Result<T>.Fail($"{key}: objeto inválido");
        return Over(block, key, standard, Epochs.Declared(root));
    }

    public static Result<T> Over<T>(JsonObject block, string key, T standard, bool strict) where T : class
    {
        if (block.Count == 0) return Result<T>.Ok(standard); // nada declarado: o próprio padrão, não uma cópia
        try
        {
            var merged = JsonSerializer.SerializeToNode(standard, Lenient)!.AsObject();
            Merge(merged, block);
            return merged.Deserialize<T>(strict ? Strict : Lenient) is { } rules ? Result<T>.Ok(rules) : Result<T>.Fail($"{key}: bloco vazio");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
        {
            return Result<T>.Fail($"{key}: {e.Message}");
        }
    }

    private static void Merge(JsonObject into, JsonObject from)
    {
        foreach (var (key, value) in from)
        {
            if (value is JsonObject inner && into[key] is JsonObject existing) Merge(existing, inner);
            else into[key] = value?.DeepClone();
        }
    }
}
