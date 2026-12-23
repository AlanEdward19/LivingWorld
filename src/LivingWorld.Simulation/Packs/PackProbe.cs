using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs;

/// <summary>Acha o campo do pacote que o motor não lê (um nome errado, por exemplo), que os loaders do cenário ignoram calados. Não há lista de campos: cada valor
/// do pacote é trocado por outros, e se nada do que o motor leu muda, nem ele reclama, o campo não existe para ele. Campo novo num loader já vale aqui.</summary>
internal sealed class PackProbe(Func<JsonNode, string?> read)
{
    /// <summary>Quantas vezes o mesmo campo é tentado em itens diferentes: um campo pode valer só num tipo de item.</summary>
    private const int TriesPerField = 4;

    private readonly Dictionary<string, (int Tries, string Path)> _unread = new(StringComparer.Ordinal);
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private JsonNode _value = null!;
    private string? _before;

    /// <summary>O caminho do primeiro campo de <paramref name="value"/> que não muda nada, ou nulo. <c>read</c> devolve o retrato do que o motor lê com
    /// aquele valor no lugar, ou nulo se ele recusa.</summary>
    public string? FirstUnread(JsonNode value, string path)
    {
        _value = value.DeepClone();
        _before = read(_value);
        Walk(_value, path, path);
        return _unread.FirstOrDefault(u => !_known.Contains(u.Key)).Value.Path;
    }

    private void Walk(JsonNode? node, string path, string field)
    {
        if (node is JsonObject { Count: > 0 } o)
            foreach (var key in o.Select(p => p.Key).Where(k => !k.StartsWith('_')).ToList())
                Visit(() => o[key], v => o[key] = v, $"{path}.{key}", $"{field}.{(int.TryParse(key, out _) ? "#" : key)}");
        else if (node is JsonArray list && list.Any(i => i is JsonObject or JsonArray))
            for (int i = 0; i < list.Count; i++)
            {
                int at = i;
                Visit(() => list[at], v => list[at] = v, $"{path}[{at}]", $"{field}[]");
            }
    }

    private void Visit(Func<JsonNode?> get, Action<JsonNode?> set, string path, string field)
    {
        var node = get();
        if (node is JsonObject { Count: > 0 } || node is JsonArray list && list.Any(i => i is JsonObject or JsonArray))
        {
            Walk(node, path, field);
            return;
        }

        if (_known.Contains(field)) return;
        var (tries, first) = _unread.GetValueOrDefault(field, (0, path));
        if (tries == TriesPerField) return;
        foreach (var other in Others(node))
        {
            set(other);
            if (read(_value) == _before) continue;
            _known.Add(field);
            break;
        }

        set(node);
        _unread[field] = (tries + 1, first);
    }

    private static IEnumerable<JsonNode?> Others(JsonNode? node)
    {
        switch (node)
        {
            case null: yield return 1; yield return "x"; yield return true; break;
            case JsonObject: yield return new JsonObject { ["x"] = 1 }; break;
            case JsonArray { Count: 0 }: yield return new JsonArray("x"); yield return new JsonArray(1); yield return new JsonArray(new JsonObject()); break;
            case JsonArray list:
                yield return new JsonArray();
                foreach (var item in Others(list[0])) yield return new JsonArray([item, .. list.Skip(1).Select(i => i?.DeepClone())]);
                break;
            case JsonValue v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False: yield return !v.GetValue<bool>(); break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String: yield return v.GetValue<string>() + "x"; yield return ""; break;
            case JsonValue v when decimal.TryParse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var number):
                foreach (var other in new[] { number + 1, number - 1, 0, number / 2, number * 2 + 1 })
                    if (other != number) yield return decimal.IsInteger(other) ? JsonValue.Create((long)Math.Clamp(other, long.MinValue, long.MaxValue)) : JsonValue.Create(other);
                break;
        }

        // o tipo errado: quem lê o campo costuma recusar
        yield return new JsonArray(new JsonArray(new JsonObject()));
    }

    /// <summary>Tudo o que há dentro de <paramref name="value"/>, em texto: dois objetos com o mesmo dado dão o mesmo texto.</summary>
    public static string Portrait(object? value)
    {
        var text = new StringBuilder();
        Write(value, text, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return text.ToString();
    }

    private static void Write(object? value, StringBuilder text, HashSet<object> inside)
    {
        var type = value?.GetType();
        if (value is null or Delegate or Type) text.Append('~');
        else if (value is string or decimal || type!.IsPrimitive || type.IsEnum) text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{value}|");
        else if (value is JsonNode json) text.Append(json.ToJsonString());
        else if (type.IsValueType || inside.Add(value))
        {
            text.Append('(');
            if (value is IEnumerable list)
                foreach (var item in list) Write(item, text, inside);
            else
                foreach (var field in FieldsOf(type)) Write(field.GetValue(value), text, inside);
            text.Append(')');
            if (!type.IsValueType) inside.Remove(value);
        }
    }

    private static readonly ConditionalWeakTable<Type, FieldInfo[]> Cache = [];

    private static FieldInfo[] FieldsOf(Type type) => Cache.GetValue(type, static t =>
    {
        var fields = new List<FieldInfo>();
        for (var at = t; at is not null && at != typeof(object); at = at.BaseType)
            fields.AddRange(at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
        return [.. fields];
    });
}
