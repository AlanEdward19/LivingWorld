using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LivingWorld.Simulation.Packs;

/// <summary>Junta os pacotes ao cenário, um de cada vez, e lembra de que pacote veio cada item: é o que deixa o erro dizer o pacote e o campo.
/// Colisão só passa com substituição declarada, que troca o item inteiro.</summary>
internal sealed partial class PackMerge(JsonObject scenario)
{
    private readonly Dictionary<string, string> _origin = new(StringComparer.Ordinal); // caminho do item ou campo → id do pacote que o pôs
    private readonly Dictionary<JsonNode, (string Pack, int Index)> _items = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private WorldPack _pack = null!;
    private PackShape _shape = null!;

    public sealed class Refused(string message) : Exception(message);

    /// <summary>Aplica todos os blocos de <paramref name="pack"/>; <see cref="Refused"/> com o caminho do campo quando algo colide.</summary>
    public void Apply(WorldPack pack, PackBlockRegistry registry)
    {
        _pack = pack;
        _used.Clear();
        foreach (var (key, value) in pack.Blocks)
        {
            _shape = registry.Find(key)!.Shape;
            foreach (var (field, number) in _shape.Defaults ?? new Dictionary<string, int>())
                scenario[field] ??= number;
            if (!IsKind(value!, _shape.Kind)) throw new Refused($"blocks.{key}: precisa ser {KindName(_shape.Kind)}");
            CheckFields(value!, key, key);
            Put(scenario, key, value!, key);
        }

        foreach (var token in pack.Replaces)
            if (!_used.Contains(token) && (token.Contains('/') || !Declares(pack.Blocks, token)))
                throw new Refused($"replaces: '{token}' não troca nada (o cenário não tem, ou o pacote não traz)");
    }

    /// <summary>O erro do validador do cenário com o índice do item dentro do pacote (o do cenário mesclado não diz nada a quem escreveu o pacote).</summary>
    public string Locate(string error, string block, PackShape shape)
    {
        if (!error.StartsWith(block, StringComparison.Ordinal)) return $"blocks.{block}: {error}"; // o loader lançou, ou culpou outro campo por causa deste
        var match = IndexedPath().Match(error);
        if (!match.Success || Resolve(scenario, match.Groups["path"].Value) is not JsonArray list) return $"blocks.{error}";
        int index = int.Parse(match.Groups["index"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (KeyOf(shape, match.Groups["path"].Value, list) is not ("id" or "object")) return $"blocks.{error}"; // Disease.Diseases[7] já é o id, não o índice
        if (index >= list.Count || list[index] is not { } item) return $"blocks.{error}";
        return _items.TryGetValue(item, out var from) && from.Pack == _pack.Id
            ? $"blocks.{match.Groups["path"].Value}[{from.Index}]{error[match.Length..]}"
            : $"deixa inválido o que já existia: {match.Groups["path"].Value}/{item["id"] ?? item["object"]}{error[match.Length..]}";
    }

    [GeneratedRegex(@"^(?<path>[A-Za-z.]+)\[(?<index>\d+)\]")]
    private static partial Regex IndexedPath();

    private static bool IsKind(JsonNode value, PackValue kind) => (value.GetValueKind(), kind) switch
    {
        (JsonValueKind.Object, PackValue.Object) or (JsonValueKind.Array, PackValue.List) or (JsonValueKind.Number, PackValue.Number)
            or (JsonValueKind.True or JsonValueKind.False, PackValue.Boolean) or (JsonValueKind.String, PackValue.Text) => true,
        _ => false,
    };

    private static string KindName(PackValue kind) => kind switch
    {
        PackValue.List => "uma lista",
        PackValue.Number => "um número",
        PackValue.Boolean => "true ou false",
        PackValue.Text => "um texto",
        _ => "um objeto",
    };

    private void Put(JsonObject parent, string key, JsonNode? value, string path)
    {
        var current = parent[key];
        if (PackShape.Matches(_shape.Append, path))
        {
            if (value is not JsonArray extra) throw new Refused($"blocks.{path}: precisa ser uma lista");
            var target = List(parent, key, path);
            foreach (var item in extra) target.Add(item?.DeepClone());
        }
        else if (Declared(path) || !parent.ContainsKey(key) && (value is null || PackShape.Matches(_shape.Atomic, path))) Set(parent, key, value, path);
        else if (value is JsonObject add && current is null or JsonObject && !PackShape.Matches(_shape.Atomic, path))
        {
            if (current is null) parent[key] = new JsonObject();
            foreach (var (name, child) in add)
            {
                Put(parent[key]!.AsObject(), name, child, $"{path}.{name}");
            }
        }
        else if (value is JsonArray ids && PackShape.Matches(_shape.Sets, path)) AddIds(List(parent, key, path), ids, path);
        else if (value is JsonArray items && current is null or JsonArray && KeyOf(_shape, path, items, current as JsonArray) is { } field)
            AddItems(List(parent, key, path), items, path, field);
        else if (current is null) Set(parent, key, value, path);
        else if (!JsonNode.DeepEquals(current, value))
            throw new Refused($"blocks.{path}: já tem valor{From(path)}; declare \"{path}\" em replaces para trocar");
    }

    private void Set(JsonObject parent, string key, JsonNode? value, string path)
    {
        parent[key] = value?.DeepClone();
        _origin[path] = _pack.Id;
        if (parent[key] is not JsonArray list) return;
        for (int i = 0; i < list.Count; i++)
            if (list[i] is { } item) _items[item] = (_pack.Id, i);
    }

    private void AddIds(JsonArray target, JsonArray ids, string path)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            var text = ids[i]?.ToJsonString();
            if (target.Any(t => t?.ToJsonString() == text)) throw new Refused($"blocks.{path}[{i}]: {text} já existe{From($"{path}/{text}")}");
            target.Add(ids[i]?.DeepClone());
            _origin[$"{path}/{text}"] = _pack.Id;
        }
    }

    private void AddItems(JsonArray target, JsonArray items, string path, string field)
    {
        var mine = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not JsonObject item || item[field]?.ToString() is not { Length: > 0 } id)
                throw new Refused($"blocks.{path}[{i}].{field}: obrigatório");
            if (!mine.Add(id)) throw new Refused($"blocks.{path}[{i}].{field}: '{id}' repetido no pacote");
            var copy = item.DeepClone();
            int at = -1;
            for (int t = 0; t < target.Count && at < 0; t++)
                if (target[t]?[field]?.ToString() == id) at = t;
            if (at < 0) target.Add(copy);
            else if (Declared($"{path}/{id}")) target[at] = copy;
            else throw new Refused($"blocks.{path}[{i}].{field}: '{id}' já existe{From($"{path}/{id}")}"
                + (_shape.Replaceable ? $"; declare \"{path}/{id}\" em replaces para trocar" : ""));
            _origin[$"{path}/{id}"] = _pack.Id;
            _items[copy] = (_pack.Id, i);
        }
    }

    private bool Declared(string token)
    {
        if (!_pack.Replaces.Contains(token)) return false;
        _used.Add(token);
        return true;
    }

    private static JsonArray List(JsonObject parent, string key, string path) => parent[key] switch
    {
        null => (JsonArray)(parent[key] = new JsonArray()),
        JsonArray list => list,
        _ => throw new Refused($"blocks.{path}: o cenário não tem uma lista aqui"),
    };

    /// <summary>O campo que identifica os itens: o declarado no bloco ou, quando todo item o tem, <c>id</c>/<c>Id</c>. Nulo = lista que só se troca inteira.</summary>
    private static string? KeyOf(PackShape shape, string path, JsonArray list, JsonArray? current = null)
    {
        if (shape.Keys?.GetValueOrDefault(path) is { } declared) return declared;
        var sample = current is { Count: > 0 } ? current : list;
        return new[] { "id", "Id" }.FirstOrDefault(f => sample.Count > 0 && sample.All(i => i is JsonObject o && o[f] is not null));
    }

    private void CheckFields(JsonNode value, string rule, string path)
    {
        if (_shape.Fields is null) return;
        if (value is JsonArray list)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] is { } item) CheckFields(item, $"{rule}[]", $"{path}[{i}]");
            return;
        }

        if (value is not JsonObject o) return;
        var known = _shape.Fields.GetValueOrDefault(rule);
        foreach (var (key, child) in o)
        {
            if (known is not null && !known.Contains(key) && key[0] != '_') throw new Refused($"blocks.{path}.{key}: campo desconhecido (use {string.Join(", ", known)})");
            if (child is not null) CheckFields(child, $"{rule}.{key}", $"{path}.{key}");
        }
    }

    private string From(string path) => _origin.TryGetValue(path, out var pack) ? $" (do pacote '{pack}')" : " (do cenário)";

    private static bool Declares(JsonObject blocks, string path) => Resolve(blocks, path) is not null;

    private static JsonNode? Resolve(JsonNode? node, string path)
    {
        foreach (var part in path.Split('.')) node = (node as JsonObject)?[part];
        return node;
    }
}
