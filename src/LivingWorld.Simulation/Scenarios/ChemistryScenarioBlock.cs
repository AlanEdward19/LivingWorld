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
        else rules = rules with { Targets = [.. rules.Targets.Select(t => Here(t, diseases)).OfType<ChemistryTarget>()] };
        return Result<ChemistryRules?>.Ok(rules);
    }

    /// <summary>#1120: o alvo padrão fala de uma doença do padrão, e a doença se reconhece pelo que ela é (a via e o nome), não pelo número: ele segue a doença para o
    /// número que ela tem neste cenário. Nulo = ela não existe aqui: o número pode ser de outra doença, agora ou quando uma nova nascer, e o remédio trataria a errada.</summary>
    private static ChemistryTarget? Here(ChemistryTarget target, DiseaseRules diseases)
    {
        if (target.Id == ChemistryRules.Fertility || DiseasePresets.PreIndustrial.Find(target.Id) is not { } known) return target;
        bool Same(DiseaseProfile d) => (d.Route, d.Name) == (known.Route, known.Name);
        if (diseases.Find(target.Id) is { } here && Same(here)) return target;
        return diseases.Diseases.FirstOrDefault(Same) is { } moved ? target with { Id = moved.Id } : null;
    }
}
