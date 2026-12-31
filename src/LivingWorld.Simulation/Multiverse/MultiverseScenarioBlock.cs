using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Bloco opcional <c>Multiverse</c> do cenário (épico #687). Ausente = desligado: o mundo, o snapshot e o hash ficam byte a
/// byte os de antes. <c>{"Multiverse": {}}</c> liga com o padrão; <c>"Enabled": false</c> desliga. Campo desconhecido ou fora da
/// faixa é recusado com o nome dele. <c>Incursions</c> segue a mesma regra dentro dele: omitido num mundo novo, vale o padrão. <c>Signature</c> (#1172) também.</summary>
public static class MultiverseScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static Result<MultiverseRules?> Read(string json)
    {
        if (JsonNode.Parse(json)?["Multiverse"] is not { } node) return Result<MultiverseRules?>.Ok(null);
        if (node is not JsonObject block) return Result<MultiverseRules?>.Fail("Multiverse: objeto");
        var copy = block.DeepClone().AsObject();
        if (copy["Enabled"] is { } enabled)
        {
            if (enabled is not JsonValue flag || !flag.TryGetValue(out bool on)) return Result<MultiverseRules?>.Fail("Multiverse.Enabled: true ou false");
            if (!on) return Result<MultiverseRules?>.Ok(null);
            copy.Remove("Enabled");
        }
        bool collides = true;
        if (copy["Incursions"] is JsonObject incursions && incursions["Enabled"] is { } wanted)
        {
            if (wanted is not JsonValue flag || !flag.TryGetValue(out collides)) return Result<MultiverseRules?>.Fail("Multiverse.Incursions.Enabled: true ou false");
            incursions.Remove("Enabled");
        }
        bool signed = true;
        if (copy["Signature"] is JsonObject signature && signature["Enabled"] is { } asked)
        {
            if (asked is not JsonValue flag || !flag.TryGetValue(out signed)) return Result<MultiverseRules?>.Fail("Multiverse.Signature.Enabled: true ou false");
            signature.Remove("Enabled");
        }
        try
        {
            var rules = copy.Deserialize<MultiverseRules>(Options)!;
            rules = rules with { Incursions = collides ? rules.Incursions ?? IncursionRules.Default : null, Signature = signed ? rules.Signature ?? SignatureRules.Default : null };
            return (rules.Validate() ?? CostError(rules)) is { } error ? Result<MultiverseRules?>.Fail(error) : Result<MultiverseRules?>.Ok(rules);
        }
        catch (JsonException e)
        {
            return Result<MultiverseRules?>.Fail($"Multiverse{e.Path?.TrimStart('$')}: {e.Message}");
        }
    }

    /// <summary>#1166: o que uma etapa cobra se escreve como o custo de um poder, e é conferido pelo mesmo registro.</summary>
    private static string? CostError(MultiverseRules rules)
    {
        for (int i = 0; i < (rules.Passages?.Count ?? 0); i++)
            foreach (var step in Enum.GetValues<PassageStep>())
            {
                var costs = rules.Passages![i].Stage(step).Costs;
                for (int j = 0; j < costs.Count; j++)
                    if (ExtraordinaryPrimitiveCatalog.Validate(ExtraordinaryMechanicRegistry.Default, costs[j], ExtraordinaryMechanicKind.Cost) is { IsSuccess: false } wrong)
                        return $"Multiverse.Passages[{i}].{step}.Costs[{j}]: {wrong.Error}";
            }
        for (int i = 0; i < (rules.Signature?.Suppressors.Count ?? 0); i++)
            for (int j = 0; j < rules.Signature!.Suppressors[i].Costs.Count; j++)
                if (ExtraordinaryPrimitiveCatalog.Validate(ExtraordinaryMechanicRegistry.Default, rules.Signature.Suppressors[i].Costs[j], ExtraordinaryMechanicKind.Cost) is { IsSuccess: false } wrong)
                    return $"Multiverse.Signature.Suppressors[{i}].Costs[{j}]: {wrong.Error}";
        return null;
    }
}
