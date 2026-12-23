using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cities;

/// <summary>#46: lê o bloco opcional <c>BuildingTypes</c> (<c>[{Id, Name}]</c>), os tipos de prédio que o autor criou. O que o tipo tem dentro é o que o
/// cenário já sabia dizer (<c>Furnishings</c>, <c>Rooms.plans</c>); aqui fica o nome. Sem o bloco, nulo.</summary>
public static class BuildingTypesLoader
{
    public const int MaxNameLength = 40;

    public static Result<IReadOnlyList<BuildingTypeLabel>?> Load(JsonObject root)
    {
        static Result<IReadOnlyList<BuildingTypeLabel>?> Fail(string error) => Result<IReadOnlyList<BuildingTypeLabel>?>.Fail(error);
        if (root["BuildingTypes"] is null) return Result<IReadOnlyList<BuildingTypeLabel>?>.Ok(null);
        if (root["BuildingTypes"] is not JsonArray items) return Fail("BuildingTypes: precisa ser uma lista");
        // lista vazia ou ausente = qualquer tipo vale (PopulationCatalog.IsValid), como nos períodos do menu
        var known = (root["LocationTypeIds"] as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue(out int id) ? id : (int?)null).ToHashSet();
        var types = new List<BuildingTypeLabel>();
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not JsonObject item) return Fail($"BuildingTypes[{i}]: item inválido");
            if (item.FirstOrDefault(p => p.Key is not ("Id" or "Name")).Key is { } other) return Fail($"BuildingTypes[{i}].{other}: campo desconhecido");
            if (item["Id"] is not JsonValue idNode || !idNode.TryGetValue(out int id)) return Fail($"BuildingTypes[{i}].Id: campo obrigatório ausente ou inválido");
            if (known is { Count: > 0 } && !known.Contains(id)) return Fail($"BuildingTypes[{i}].Id: {id} não está em LocationTypeIds");
            if (types.Any(t => t.Id == id)) return Fail($"BuildingTypes[{i}].Id: {id} repetido");
            if (item["Name"] is not JsonValue nameNode || !nameNode.TryGetValue(out string? name) || string.IsNullOrWhiteSpace(name))
                return Fail($"BuildingTypes[{i}].Name: campo obrigatório ausente ou inválido");
            if (name.Length > MaxNameLength || name.Any(char.IsControl)) return Fail($"BuildingTypes[{i}].Name: até {MaxNameLength} letras, sem quebra de linha");
            types.Add(new BuildingTypeLabel(id, name.Trim()));
        }

        return Result<IReadOnlyList<BuildingTypeLabel>?>.Ok(types.Count == 0 ? null : types);
    }
}
