using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Emergence;

/// <summary>#183: o que a época já sabe quando o mundo começa. A lista opcional <c>Known</c> (<c>[{"Category": "paving", "Axes": [6, 6, 4]}]</c>)
/// põe no mundo técnicas já adotadas por todas as cidades da cultura inicial, do mesmo jeito que uma descoberta as poria: quem as lê (o calçamento, o
/// poço, a obra da casa, a contracepção) não sabe se nasceram com o mundo. Ausente = ninguém sabe nada ainda, como sempre foi. O teto de cada eixo é o
/// de <c>Paving.AxisMax</c>; técnica que nada lê é recusada.</summary>
public static class KnownTechnologies
{
    public const string Key = "Known";

    /// <summary>Quantos eixos tem o vetor de uma técnica (tempo, habilidade e gente), os mesmos de quem descobre andando.</summary>
    public const int AxisCount = 3;

    public static Result<IReadOnlyList<(string Category, TechnologyVector Vector)>> Load(string json, PavingRules rules)
    {
        static Result<IReadOnlyList<(string, TechnologyVector)>> Fail(string message) => Result<IReadOnlyList<(string, TechnologyVector)>>.Fail(message);
        var known = new List<(string, TechnologyVector)>();
        if (JsonNode.Parse(json)?[Key] is not { } node) return Result<IReadOnlyList<(string, TechnologyVector)>>.Ok(known);
        if (node is not JsonArray list) return Fail($"{Key}: precisa ser uma lista");
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"{Key}[{i}]";
            if (list[i] is not JsonObject entry) return Fail($"{at}: precisa ser um objeto");
            foreach (var (field, _) in entry)
                if (field is not ("Category" or "Axes")) return Fail($"{at}.{field}: campo desconhecido");
            if (entry["Category"] is not JsonValue c || !c.TryGetValue(out string? category) || string.IsNullOrWhiteSpace(category))
                return Fail($"{at}.Category: ausente ou vazia");
            if (!Read(category)) return Fail($"{at}.Category: nada no mundo usa a técnica '{category}'");
            if (entry["Axes"] is not JsonArray axes || axes.Count != AxisCount)
                return Fail($"{at}.Axes: precisa de {AxisCount} valores, um por eixo");
            var vector = new int[axes.Count];
            for (int a = 0; a < vector.Length; a++)
                if (axes[a] is not JsonValue v || !v.TryGetValue(out vector[a]) || vector[a] < 0 || vector[a] > rules.AxisMax)
                    return Fail($"{at}.Axes[{a}]: inteiro de 0 a {rules.AxisMax}");
            known.Add((category, new TechnologyVector(vector)));
        }
        return Result<IReadOnlyList<(string, TechnologyVector)>>.Ok(known);
    }

    /// <summary>Alguém no motor lê a técnica? As partes da casa vêm por nome depois do prefixo (#218); a de evitar filho, pelo nome que
    /// <c>Reproduction.Contraception.Category</c> dá (o padrão é conferido aqui).</summary>
    private static bool Read(string category) =>
        category is PavingTechnique.Category or WellTechnique.Category or BridgeDecision.Category or Domain.Population.Body.ContraceptionRules.FertilityControlCategory
        || category.StartsWith(BuildingCraft.CategoryPrefix, StringComparison.Ordinal);

    public static void Seed(WorldState world, CultureId culture, IReadOnlyList<(string Category, TechnologyVector Vector)> known)
    {
        if (known.Count == 0) return;
        var cities = world.ActiveCities().OrderBy(c => c.Id.Value).Select(c => c.Id).ToList();
        if (cities.Count == 0) return;
        foreach (var (category, vector) in known)
            world.AddTechnology(new Technology(culture, category, vector, world.CurrentDate.TotalHours, cities[0], null, cities));
    }
}
