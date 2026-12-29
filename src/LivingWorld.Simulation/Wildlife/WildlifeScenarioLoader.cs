using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>O que o cenário declara de vida selvagem: a regra e o ciclo de vida das espécies (nulo = o do motor).</summary>
public sealed record WildlifeScenario(WildlifeRules Rules, IReadOnlyList<AnimalSpeciesRules>? Life);

/// <summary>Bloco opcional <c>Wildlife</c> do cenário JSON (#167): ausente = mundo sem animais, como antes. Presente exige <c>Enabled</c>; campo que
/// faltar vale o de <see cref="WildlifeRules.Default"/>; <c>Species</c> troca a lista inteira e <c>Life</c> (o ciclo: fome, cria, presa) troca a do
/// motor. Campo desconhecido, tipo errado, faixa e espécie sem ciclo são erro com o nome do campo.</summary>
public static class WildlifeScenarioLoader
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static Result<WildlifeScenario?> Load(string json, EconomyScenarioData economy)
    {
        var node = JsonNode.Parse(json)?["Wildlife"];
        if (node is null) return Result<WildlifeScenario?>.Ok(null);
        if (node is not JsonObject given) return Fail("Wildlife: objeto inválido");
        if (given["Enabled"] is not JsonValue flag || !flag.TryGetValue(out bool enabled)) return Fail("Wildlife.Enabled: campo obrigatório ausente ou inválido");

        var block = given.DeepClone().AsObject();
        IReadOnlyList<AnimalSpeciesRules>? life = null;
        WildlifeRules rules;
        try
        {
            if (block["Life"] is { } lifeNode) life = lifeNode.Deserialize<List<AnimalSpeciesRules>>(Strict);
            block.Remove("Life");
            var merged = JsonSerializer.SerializeToNode(WildlifeRules.Default, Strict)!.AsObject();
            foreach (var (name, value) in block)
            {
                if (name == nameof(WildlifeRules.Hunting) && value is JsonObject hunting)
                    foreach (var (field, inner) in hunting) merged[name]![field] = inner?.DeepClone();
                else merged[name] = value?.DeepClone();
            }
            rules = merged.Deserialize<WildlifeRules>(Strict)!;
        }
        catch (JsonException ex)
        {
            return Fail($"Wildlife{ex.Path?.TrimStart('$')}: campo desconhecido ou valor inválido");
        }
        if (rules.Species is null) return Fail("Wildlife.Species: valor inválido");
        if (rules.Hunting is null) return Fail("Wildlife.Hunting: valor inválido");
        if (rules.Problem() is { } problem) return Fail("Wildlife." + problem);
        if (LifeProblem(life) is { } bad) return Fail("Wildlife." + bad);
        if (!enabled) return Result<WildlifeScenario?>.Ok(null);

        if (Clash(rules, life ?? Scenarios.ScenarioRunner.WildAnimalSpeciesRules, economy) is { } clash) return Fail(clash);
        return Result<WildlifeScenario?>.Ok(new WildlifeScenario(rules, life));

        static Result<WildlifeScenario?> Fail(string error) => Result<WildlifeScenario?>.Fail(error);
    }

    /// <summary>Espécie sem ciclo de vida, e carne com o número de outra coisa do cenário.</summary>
    internal static string? Clash(WildlifeRules rules, IReadOnlyList<AnimalSpeciesRules> life, EconomyScenarioData economy)
    {
        var known = life.Select(l => l.Species).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < rules.Species.Count; i++)
            if (!known.Contains(rules.Species[i].Species)) return $"Wildlife.Species[{i}].Species: '{rules.Species[i].Species}' não tem ciclo de vida (Life)";
        return rules.Hunting.Enabled && economy.Rules.Enabled && MeatClash(rules.Hunting.MeatResourceId, economy)
            ? $"Wildlife.Hunting.MeatResourceId: o recurso {rules.Hunting.MeatResourceId} já é outra coisa no cenário" : null;
    }

    private static bool MeatClash(int meat, EconomyScenarioData economy) =>
        meat == economy.Rules.FoodResourceId || meat == economy.Rules.WaterResourceId || economy.Catalog.IsTool(meat)
        || economy.Catalog.Recipes.Values.Any(r => r.Outputs.ContainsKey(meat) || r.Inputs.ContainsKey(meat));

    private static string? LifeProblem(IReadOnlyList<AnimalSpeciesRules>? life)
    {
        if (life is null) return null;
        var names = life.Where(l => l is not null).Select(l => l.Species).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < life.Count; i++)
        {
            var l = life[i];
            string at = $"Life[{i}]";
            if (l is null || string.IsNullOrWhiteSpace(l.Species)) return $"{at}.Species: obrigatório";
            if (life.Take(i).Any(o => o.Species == l.Species)) return $"{at}.Species: '{l.Species}' repetida";
            if (l.PredatorOf is { Length: > 0 } prey && !names.Contains(prey)) return $"{at}.PredatorOf: '{prey}' não está em Life";
            if (l.Diet is not (null or AnimalSpeciesRules.FloraDiet)) return $"{at}.Diet: só '{AnimalSpeciesRules.FloraDiet}' ou ausente";
            foreach (var (name, value, max) in new[] {
                ("HungerDecayPerTick", l.HungerDecayPerTick, 100.0), ("ReproduceEnergyThreshold", l.ReproduceEnergyThreshold, 100), ("ReproduceRadius", l.ReproduceRadius, 50),
                ("ReproduceProbability", l.ReproduceProbability, 1), ("PredationProbability", l.PredationProbability, 1), ("AnnualMortality", l.AnnualMortality, 1),
                ("ForageRadius", l.ForageRadius, 50), ("MealEnergy", l.MealEnergy, 100), ("BreedStartMonth", l.BreedStartMonth, 11), ("BreedEndMonth", l.BreedEndMonth, 11) })
                if (!double.IsFinite(value) || value < 0 || value > max) return $"{at}.{name}: deve ficar em 0..{max}";
            if (l.LitterSize is < 1 or > 20) return $"{at}.LitterSize: deve ficar em 1..20";
            if (l.GestationDays < 0) return $"{at}.GestationDays: deve ser >= 0";
        }
        return null;
    }
}
