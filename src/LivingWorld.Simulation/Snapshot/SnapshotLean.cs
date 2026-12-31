using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Health;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Snapshot;

/// <summary>O texto do save sem o que a leitura já sabe (#1338): nas doenças, nos contágios e nas receitas sai o campo com o valor que ele tem quando falta e o
/// que é conta de outros campos. A doença que descende de uma do cenário diz de qual (<see cref="Like"/>) e só o que mudou; <see cref="Resolve"/> devolve o resto.
/// Save antigo, com tudo escrito, abre igual. O hash não passa por aqui.</summary>
internal static class SnapshotLean
{
    /// <summary>No perfil de uma linhagem: o id da doença do cenário de que vem todo campo que não está escrito.</summary>
    public const string Like = "Like";

    private static readonly Row Infection = Row.Of(new Infection(default, 0, 0));
    private static readonly Row Strain = Row.Of(new DiseaseStrain(0, null!, default, null, 0, 0, default));
    private static readonly Row Profile = Row.Of(new DiseaseProfile(0, 0, 0, 0, 0));
    private static readonly Row Extinct = Row.Of(new ExtinctDisease(0, null!, default, null, 0, 0, 0, 0, 0, 0, 0, false, false));
    private static readonly Row Recipe = Row.Of(new ProductionRecipe(new Dictionary<int, long>(), null!, null, 0));

    public static void Apply(JsonObject root)
    {
        foreach (var infection in Rows(root[nameof(WorldState.Infections)])) Infection.Trim(infection);
        if (root[nameof(WorldState.Diseases)] is JsonObject book)
        {
            foreach (var strain in Rows(book[nameof(DiseaseLedger.Living)]))
            {
                if (strain[nameof(DiseaseStrain.Profile)] is JsonObject profile)
                {
                    if (strain[nameof(DiseaseStrain.RootId)] is { } id && ScenarioProfile(root, id) is { } family) Profile.TrimLike(profile, family, id);
                    else Profile.Trim(profile);
                }

                Strain.Trim(strain);
            }

            foreach (var gone in Rows(book[nameof(DiseaseLedger.Extinct)])) Extinct.Trim(gone);
        }

        if (root[nameof(WorldState.EconomyCatalog)] is JsonObject catalog && catalog[nameof(EconomyCatalog.Recipes)] is JsonObject recipes)
            foreach (var (_, recipe) in recipes)
                if (recipe is JsonObject row) Recipe.Trim(row);
    }

    /// <summary>Devolve às linhagens o que elas herdaram da doença do cenário.</summary>
    public static void Resolve(JsonObject root)
    {
        if (root[nameof(WorldState.Diseases)] is not JsonObject book) return;
        foreach (var strain in Rows(book[nameof(DiseaseLedger.Living)]))
        {
            if (strain[nameof(DiseaseStrain.Profile)] is not JsonObject profile || profile[Like] is not { } id) continue;
            var family = ScenarioProfile(root, id) ?? throw new JsonException($"a doença {strain[nameof(DiseaseStrain.Id)]} descende da {id}, que o cenário salvo não tem");
            foreach (var (name, value) in family)
                if (!profile.ContainsKey(name)) profile[name] = value?.DeepClone();
            profile.Remove(Like);
        }
    }

    private static JsonObject? ScenarioProfile(JsonObject root, JsonNode id) =>
        Rows(root[nameof(WorldState.DiseaseRules)]?[nameof(DiseaseRules.Diseases)]).FirstOrDefault(p => JsonNode.DeepEquals(p[nameof(DiseaseProfile.Id)], id));

    private static IEnumerable<JsonObject> Rows(JsonNode? list) => list is JsonArray rows ? rows.OfType<JsonObject>() : [];

    /// <summary>O que uma linha de um tipo não precisa dizer.</summary>
    private sealed record Row(JsonObject Untold, HashSet<string> Derived)
    {
        /// <param name="blank">A linha que a leitura monta quando nenhum campo está escrito.</param>
        public static Row Of<T>(T blank) => new(
            JsonSerializer.SerializeToNode(blank, WorldSnapshot.SnapshotJsonOptions)!.AsObject(),
            typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is null).Select(p => p.Name).ToHashSet(StringComparer.Ordinal));

        public void Trim(JsonObject row) => Trim(row, Untold);

        public void TrimLike(JsonObject row, JsonObject model, JsonNode id)
        {
            if (model.Any(field => !row.ContainsKey(field.Key))) return; // o que ela não tem e a outra tem voltaria por engano: fica tudo escrito
            Trim(row, model);
            row[Like] = id.DeepClone();
        }

        private void Trim(JsonObject row, JsonObject known)
        {
            foreach (string name in row.Select(field => field.Key).ToArray())
                if (Derived.Contains(name) || known.TryGetPropertyValue(name, out var untold) && JsonNode.DeepEquals(row[name], untold)) row.Remove(name);
        }
    }
}
