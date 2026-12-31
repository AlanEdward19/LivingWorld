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
/// faixa é recusado com o nome dele. <c>Incursions</c> segue a mesma regra dentro dele: omitido num mundo novo, vale o padrão. <c>Signature</c> (#1172) e <c>Alteration</c> (#1173) e <c>Guardian</c> (#1174) e <c>Meeting</c> (#1453) também.</summary>
public static class MultiverseScenarioBlock
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>As partes que num mundo novo valem por padrão, e se desligam com <c>"Enabled": false</c>.</summary>
    private static readonly string[] Parts = ["Incursions", "Signature", "Alteration", "Guardian", "Meeting"];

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
        var off = new HashSet<string>(StringComparer.Ordinal);
        foreach (string part in Parts)
        {
            if (copy[part] is not JsonObject inner || inner["Enabled"] is not { } wanted) continue;
            if (wanted is not JsonValue flag || !flag.TryGetValue(out bool on)) return Result<MultiverseRules?>.Fail($"Multiverse.{part}.Enabled: true ou false");
            if (!on) off.Add(part);
            inner.Remove("Enabled");
        }
        try
        {
            var rules = copy.Deserialize<MultiverseRules>(Options)!;
            rules = rules with
            {
                Incursions = off.Contains("Incursions") ? null : rules.Incursions ?? IncursionRules.Default,
                Signature = off.Contains("Signature") ? null : rules.Signature ?? SignatureRules.Default,
                Alteration = off.Contains("Alteration") ? null : rules.Alteration ?? AlterationRules.Default,
                Guardian = off.Contains("Guardian") ? null : rules.Guardian ?? GuardianRules.Default,
                Meeting = off.Contains("Meeting") ? null : rules.Meeting ?? MeetingRules.Default,
            };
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
