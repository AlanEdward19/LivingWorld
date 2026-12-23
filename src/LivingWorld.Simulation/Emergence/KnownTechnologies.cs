using System.Text.Json.Nodes;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Emergence;

/// <summary>#183: o que a época já sabe quando o mundo começa. A lista opcional <c>Emergence.Known</c> (<c>[{"Category": "paving", "Axes": [6, 6, 4]}]</c>)
/// põe no mundo tecnologias já adotadas por todas as cidades da cultura inicial, do mesmo jeito que uma descoberta as poria: quem as lê (o passo, o
/// calçamento, a contracepção) não sabe se nasceram com o mundo. Ausente = ninguém sabe nada ainda, como sempre foi.</summary>
public static class KnownTechnologies
{
    public static Result<IReadOnlyList<(string Category, TechnologyVector Vector)>> Load(string json, EmergenceRules rules)
    {
        static Result<IReadOnlyList<(string, TechnologyVector)>> Fail(string message) => Result<IReadOnlyList<(string, TechnologyVector)>>.Fail(message);
        var known = new List<(string, TechnologyVector)>();
        if (JsonNode.Parse(json)?["Emergence"]?["Known"] is not { } node) return Result<IReadOnlyList<(string, TechnologyVector)>>.Ok(known);
        if (node is not JsonArray list) return Fail("Emergence.Known: precisa ser uma lista");
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Emergence.Known[{i}]";
            if (list[i]?["Category"] is not JsonValue c || !c.TryGetValue(out string? category) || string.IsNullOrWhiteSpace(category))
                return Fail($"{at}.Category: ausente ou vazia");
            if (list[i]?["Axes"] is not JsonArray axes || axes.Count != rules.AxisCount)
                return Fail($"{at}.Axes: precisa de {rules.AxisCount} valores, um por eixo");
            var vector = new int[axes.Count];
            for (int a = 0; a < vector.Length; a++)
                if (axes[a] is not JsonValue v || !v.TryGetValue(out vector[a]) || vector[a] < 0 || vector[a] > rules.AxisMax)
                    return Fail($"{at}.Axes[{a}]: inteiro de 0 a {rules.AxisMax}");
            known.Add((category, new TechnologyVector(vector)));
        }
        return Result<IReadOnlyList<(string, TechnologyVector)>>.Ok(known);
    }

    public static void Seed(WorldState world, CultureId culture, IReadOnlyList<(string Category, TechnologyVector Vector)> known)
    {
        var cities = world.ActiveCities().OrderBy(c => c.Id.Value).Select(c => c.Id).ToList();
        if (cities.Count == 0) return;
        foreach (var (category, vector) in known)
            world.AddTechnology(new Technology(culture, category, vector, world.CurrentDate.TotalHours, cities[0], null, cities));
    }
}
