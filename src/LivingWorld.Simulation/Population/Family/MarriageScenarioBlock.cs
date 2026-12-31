using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Bloco opcional <c>Marriage</c> do cenário/período (#192): <c>{"Marriage": {"Enabled": true, "Common": {"UsualAgeWomen":
/// 22}, "Cultures": [{"Culture": 2, "OwnHome": false, "Service": null}]}}</c>. O costume é de cada época e lugar: bloco ausente ou
/// <c>"Enabled": false</c> = mundo sem costume nenhum (ninguém repara em idade, casa nem dote). Campo ausente num bloco declarado = o
/// do noroeste europeu pré-industrial. Validado na carga: erro cita o campo e recusa.</summary>
public static class MarriageScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<FamilyRules> Apply(string json, FamilyRules rules)
    {
        if (JsonNode.Parse(json)?["Marriage"] is not { } node) return Result<FamilyRules>.Ok(rules with { Marriage = null });
        if (node is not JsonObject block) return Result<FamilyRules>.Fail("Marriage: deve ser um objeto");
        if (block["Enabled"] is { } enabled)
        {
            if (enabled.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) return Result<FamilyRules>.Fail("Marriage.Enabled: deve ser true ou false");
            if (enabled.GetValueKind() == JsonValueKind.False) return Result<FamilyRules>.Ok(rules with { Marriage = null });
        }
        foreach (var (name, _) in block)
            if (name is not ("Enabled" or "Common" or "Cultures")) return Result<FamilyRules>.Fail($"Marriage.{name}: campo desconhecido");
        MarriageCustomRules custom;
        try
        {
            custom = new MarriageCustomRules
            {
                Common = block["Common"]?.Deserialize<MarriageCustom>(Options) ?? new(),
                Cultures = block["Cultures"]?.Deserialize<List<MarriageCustom>>(Options) is { Count: > 0 } own ? own.OrderBy(c => c.Culture).ToList() : null,
            };
        }
        catch (JsonException e) { return Result<FamilyRules>.Fail($"Marriage: {e.Message}"); }
        return custom.Validate() is { } error ? Result<FamilyRules>.Fail(error) : Result<FamilyRules>.Ok(rules with { Marriage = custom });
    }
}
