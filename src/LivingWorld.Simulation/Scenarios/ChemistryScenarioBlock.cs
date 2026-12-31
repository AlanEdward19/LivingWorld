using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Bloco opcional <c>Invention.Chemistry</c> do cenário (#177): a química da natureza. Ausente = sem química (o mundo de sempre);
/// <c>{}</c> = a química padrão; cada campo presente troca o do padrão. Validado na borda, com o campo errado no erro.</summary>
public static class ChemistryScenarioBlock
{
    public const string Path = "Invention.Chemistry";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<ChemistryRules?> Read(string json, DiseaseRules diseases) => ReadBlock(JsonNode.Parse(json)?["Invention"]?["Chemistry"], diseases);

    internal static Result<ChemistryRules?> ReadBlock(JsonNode? node, DiseaseRules diseases)
    {
        if (node is null) return Result<ChemistryRules?>.Ok(null);
        if (node is not JsonObject block) return Result<ChemistryRules?>.Fail($"{Path}: deve ser um objeto");
        ChemistryRules rules;
        try { rules = block.Deserialize<ChemistryRules>(Json)!; }
        catch (JsonException e) { return Result<ChemistryRules?>.Fail($"{Path}{(e.Path is { Length: > 1 } p ? p[1..] : "")}: {e.Message}"); }
        if (rules.Validate() is { } error) return Result<ChemistryRules?>.Fail($"{Path}.{error}");
        if (block.Any(field => string.Equals(field.Key, nameof(ChemistryRules.Targets), StringComparison.OrdinalIgnoreCase)))
        {
            for (int i = 0; i < rules.Targets.Count; i++)
                if (rules.Targets[i].Id != ChemistryRules.Fertility && diseases.Find(rules.Targets[i].Id) is null)
                    return Result<ChemistryRules?>.Fail($"{Path}.Targets[{i}].Id: doença {rules.Targets[i].Id} não existe no cenário");
        }
        else // #1120: os alvos padrão falam das doenças do padrão; onde o mesmo número é outra doença, o remédio trataria a errada
            foreach (var target in rules.Targets)
                if (target.Id != ChemistryRules.Fertility && diseases.Find(target.Id) is { } here && DiseasePresets.PreIndustrial.Find(target.Id) is { } known
                    && (here.Route, here.Name) != (known.Route, known.Name))
                    return Result<ChemistryRules?>.Fail($"{Path}.Targets: a doença {target.Id} deste cenário não é a do padrão; escreva os alvos dela");
        return Result<ChemistryRules?>.Ok(rules);
    }
}
