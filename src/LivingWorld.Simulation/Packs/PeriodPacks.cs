using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs;

/// <summary>#812: o campo opcional <c>Packs</c> na raiz de um período: os ids dos pacotes com que ele abre, na ordem em que se somam. É só um pedido: quem soma é a
/// criação do mundo (<see cref="WorldPackMerger"/>), e o cenário que chega ao motor já não traz o campo.</summary>
public static class PeriodPacks
{
    public const string Key = "Packs";

    /// <summary>O cenário sem o campo e os ids que ele pedia. Sem o campo, o texto volta sem tocar.</summary>
    public static Result<(string Json, IReadOnlyList<string> Ids)> Split(string scenarioJson)
    {
        if (Root(scenarioJson) is not { } root || !root.ContainsKey(Key)) return Result<(string, IReadOnlyList<string>)>.Ok((scenarioJson, []));
        var ids = new List<string>();
        if (root[Key] is not JsonArray { Count: <= WorldPack.MaxPacksPerWorld } list || !list.All(i => Add(ids, i)))
            return Result<(string, IReadOnlyList<string>)>.Fail($"{Key}: lista de ids de pacote, sem repetir (até {WorldPack.MaxPacksPerWorld}); {PackIds.Rule}");
        root.Remove(Key);
        return Result<(string, IReadOnlyList<string>)>.Ok((root.ToJsonString(), ids));
    }

    /// <summary>O motor não soma pacote. Um cenário que ainda pede algum abriria sem eles, calado: aqui ele é recusado.</summary>
    internal static string? NotApplied(string scenarioJson) =>
        Root(scenarioJson)?[Key] is { } packs && packs is not JsonArray { Count: 0 }
            ? $"{Key}: este cenário pede pacotes que ainda não foram somados a ele ({Shown(packs)}); crie o mundo pela API ou some-os antes"
            : null;

    private static string Shown(JsonNode packs) => packs.ToJsonString() is { Length: > 200 } text ? text[..200] : packs.ToJsonString();

    private static bool Add(List<string> ids, JsonNode? item)
    {
        if (item is not JsonValue value || !value.TryGetValue(out string? id) || !PackIds.IsValid(id) || ids.Contains(id)) return false;
        ids.Add(id);
        return true;
    }

    /// <summary>Nulo quando o texto nem cita o campo, ou não é um objeto (o erro dele é de quem lê o cenário).</summary>
    private static JsonObject? Root(string json)
    {
        if (!json.Contains($"\"{Key}\"", StringComparison.Ordinal)) return null;
        try
        {
            var root = JsonNode.Parse(json) as JsonObject;
            _ = root?.ContainsKey(Key); // chave repetida só é vista aqui
            return root;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null;
        }
    }
}
