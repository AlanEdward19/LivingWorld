using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;

namespace LivingWorld.Simulation.Hearth;

/// <summary>Bloco opcional <c>Hearth</c> do cenário JSON (#189): ausente = mundo sem lenha, roupa de inverno nem candeia (byte a byte o de
/// antes). Presente exige <c>Enabled</c>; cada outro campo que faltar vale o de <see cref="HearthRules.Default"/>; campo desconhecido, tipo
/// errado, faixa e recurso ou local já usado por outra coisa são erro com o nome do campo.</summary>
public static class HearthScenarioLoader
{
    public static Result<HearthRules?> Load(string json, EconomyScenarioData economy)
    {
        var node = JsonNode.Parse(json)?["Hearth"];
        if (node is null) return Result<HearthRules?>.Ok(null);
        if (node is not JsonObject block) return Fail("Hearth: objeto inválido");
        if (block["Enabled"] is not JsonValue flag || !flag.TryGetValue(out bool enabled)) return Fail("Hearth.Enabled: campo obrigatório ausente ou inválido");

        var merged = JsonSerializer.SerializeToNode(HearthRules.Default)!.AsObject();
        if (Overlay(merged, block, "Hearth") is { } unknown) return Fail(unknown);
        HearthRules rules;
        try
        {
            rules = merged.Deserialize<HearthRules>()!;
        }
        catch (JsonException ex)
        {
            return Fail($"Hearth{ex.Path?.TrimStart('$')}: valor inválido");
        }
        if (rules.Problem() is { } problem) return Fail("Hearth." + problem);
        if (!enabled) return Result<HearthRules?>.Ok(null);
        return Clash(rules, economy) is { } clash ? Fail(clash) : Result<HearthRules?>.Ok(rules);

        static Result<HearthRules?> Fail(string error) => Result<HearthRules?>.Fail(error);
    }

    private static string? Overlay(JsonObject target, JsonObject block, string path)
    {
        foreach (var (name, value) in block)
        {
            if (!target.ContainsKey(name)) return $"{path}.{name}: campo desconhecido";
            if (target[name] is JsonObject inner)
            {
                if (value is not JsonObject nested) return $"{path}.{name}: objeto inválido";
                if (Overlay(inner, nested, $"{path}.{name}") is { } error) return error;
            }
            else if (value is null) return $"{path}.{name}: valor inválido";
            else target[name] = value.DeepClone();
        }
        return null;
    }

    /// <summary>Os ids da casa aquecida não podem ser os de outra coisa do cenário: a comida que virasse lenha arderia.</summary>
    internal static string? Clash(HearthRules rules, EconomyScenarioData economy)
    {
        if (!economy.Rules.Enabled) return "Hearth.Enabled: exige EconomyEnabled";
        var recipes = economy.Catalog.Recipes;
        if (recipes.TryGetValue(rules.Yard.LocationTypeId, out var yard) && !yard.Outputs.ContainsKey(rules.FuelResourceId))
            return $"Hearth.Yard.LocationTypeId: o tipo de local {rules.Yard.LocationTypeId} já faz outra coisa";
        if (economy.Catalog.LocationTypeByProfession.TryGetValue(rules.Yard.ProfessionId, out int elsewhere) && elsewhere != rules.Yard.LocationTypeId)
            return $"Hearth.Yard.ProfessionId: o ofício {rules.Yard.ProfessionId} já trabalha no tipo de local {elsewhere}"; // #96: o ofício próprio do cenário não vira lenhador
        foreach (var (name, id) in new[] { ("FuelResourceId", rules.FuelResourceId), ("FibreResourceId", rules.FibreResourceId), ("LampResourceId", rules.LampResourceId) })
        {
            if (id == economy.Rules.FoodResourceId || id == economy.Rules.WaterResourceId || economy.Catalog.IsTool(id)
                || recipes.Any(r => r.Key != rules.Yard.LocationTypeId && (r.Value.Outputs.ContainsKey(id) || r.Value.Inputs.ContainsKey(id))))
                return $"Hearth.{name}: o recurso {id} já é outra coisa no cenário";
        }
        return null;
    }

    /// <summary>Uma cidade do cenário sem lenheiro declarado ganha o dela, como a vila de código; a vaga cresce com a gente.</summary>
    internal static Result<Unit> PlaceYards(WorldState world, int initialPopulation)
    {
        if (world.HearthRules is not { } rules) return Result<Unit>.Ok(Unit.Value);
        int sets = Math.Max(1, (initialPopulation + 99) / 100);
        foreach (var city in world.ActiveCities().ToList())
        {
            if (world.Workplaces.Any(w => w.City == city.Id && w.LocationType.Id == rules.Yard.LocationTypeId)) continue;
            var placed = WorkplacePlacer.Place(world, new InitialWorkplace(new LocationType(rules.Yard.LocationTypeId), city.Location, rules.Yard.MaxVacancies * sets,
                new Dictionary<ResourceType, long>(), new Money(rules.Yard.Treasury * sets),
                new Dictionary<ResourceType, long> { [new ResourceType(rules.FuelResourceId)] = rules.FuelPrice }));
            if (!placed.IsSuccess) return Result<Unit>.Fail(placed.Error!);
        }
        return Result<Unit>.Ok(Unit.Value);
    }
}
