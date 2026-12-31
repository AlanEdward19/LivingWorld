using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Naming;

/// <summary>#61: os blocos opcionais <c>EmergentNames</c>, <c>Novelty</c> e <c>Lineages</c>, validados na borda. Ausente (ou <c>Enabled: false</c>) = como antes.</summary>
public static class NamingBlocks
{
    public const string Names = "EmergentNames", Novelty = "Novelty", Lineages = "Lineages";

    private static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static Result<EmergentNameRules?> LoadNames(string scenario) => Load<EmergentNameRules>(scenario, Names, r => r.Enabled, r => r.Validate());

    public static Result<NoveltyRules?> LoadNovelty(string scenario) => Load<NoveltyRules>(scenario, Novelty, r => r.Enabled, r => r.Validate());

    public static Result<LineageRules?> LoadLineages(string scenario) => Load<LineageRules>(scenario, Lineages, r => r.Enabled, r => r.Validate());

    /// <summary>Lê um bloco de regra: campo desconhecido, tipo errado ou valor fora do limite recusa o cenário com o caminho do campo.</summary>
    public static Result<T?> Load<T>(string scenario, string key, Func<T, bool> enabled, Func<T, string?> validate) where T : class
    {
        if (JsonNode.Parse(scenario)?[key] is not { } block) return Result<T?>.Ok(null);
        T? rules;
        try
        {
            rules = block.Deserialize<T>(Json);
        }
        catch (JsonException ex)
        {
            return Result<T?>.Fail($"{key}{(ex.Path is { Length: > 2 } p ? p[1..] : "")}: campo desconhecido ou de tipo errado");
        }
        if (rules is null || !enabled(rules)) return Result<T?>.Ok(null);
        return validate(rules) is { } error ? Result<T?>.Fail($"{key}.{error}") : Result<T?>.Ok(rules);
    }
}
