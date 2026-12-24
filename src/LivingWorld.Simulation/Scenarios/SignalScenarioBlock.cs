using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Bloco opcional <c>Invention.Signals</c> do cenário (#187): a informação à distância. Ausente = todos sabem de tudo na hora (o
/// mundo de sempre); <c>{}</c> = as regras padrão; cada campo presente troca o do padrão. Validado na borda, com o campo errado no erro.</summary>
public static class SignalScenarioBlock
{
    public const string Path = "Invention.Signals";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>Do cenário inteiro, em texto.</summary>
    public static Result<SignalRules?> Read(string json) => ReadBlock(JsonNode.Parse(json)?["Invention"]?["Signals"]);

    internal static Result<SignalRules?> ReadBlock(JsonNode? node)
    {
        if (node is null) return Result<SignalRules?>.Ok(null);
        if (node is not JsonObject block) return Result<SignalRules?>.Fail($"{Path}: deve ser um objeto");
        try
        {
            var rules = block.Deserialize<SignalRules>(Json)!;
            return rules.Validate() is { } error ? Result<SignalRules?>.Fail($"{Path}.{error}") : Result<SignalRules?>.Ok(rules);
        }
        catch (JsonException e) { return Result<SignalRules?>.Fail($"{Path}{(e.Path is { Length: > 1 } p ? p[1..] : "")}: {e.Message}"); }
    }
}
