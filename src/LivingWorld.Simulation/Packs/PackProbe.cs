using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs;

/// <summary>Acha o campo do pacote que o motor não lê (um nome errado, por exemplo), que os loaders do cenário ignoram calados. Não há lista de campos: cada valor
/// do pacote é trocado por outros, e se nada do que o motor leu muda, nem ele reclama, o campo não existe para ele. Campo novo num loader já vale aqui.</summary>
internal sealed class PackProbe(Func<JsonNode, string?> read, long cost, PackProbe.Budget budget)
{
    /// <summary>O teto da conta de um pedido, somando todos os pacotes dele: cada leitura custa o tamanho do cenário já somado que ela lê. Conta trabalho, não
    /// relógio: o mesmo pedido tem sempre a mesma resposta. O maior cenário do jogo, inteiro num pacote só, cabe.</summary>
    internal sealed class Budget(long work)
    {
        public const int MaxFields = 2000;
        public const long MaxWork = 32L * 1024 * 1024;
        public const string Over = "os pacotes escolhidos são grandes demais para conferir; escolha menos, ou pacotes menores";

        public long Left { get; private set; } = work;

        public bool Spend(long length) => (Left -= length) >= 0;
    }

    /// <summary>Campos sem efeito à espera de outro item em que valham. Os cenários do jogo não passam de poucos; um pacote com mais do que isto está errado.</summary>
    private const int MaxPending = 16;

    /// <summary>Quantas vezes o mesmo campo é tentado em itens diferentes: um campo pode valer só num tipo de item.</summary>
    private const int TriesPerField = 4;

    private readonly Dictionary<string, (int Tries, string Path)> _unread = new(StringComparer.Ordinal);
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private JsonNode _value = null!;
    private string? _before, _error;
    private bool _refused; // o motor não aceita o bloco nem como veio (ou o validador dele já confere campo a campo): não há o que comparar

    /// <summary>O erro do primeiro campo de <paramref name="value"/> que não muda nada (<c>caminho: motivo</c>), ou nulo. <c>read</c> devolve o retrato do que o motor lê com
    /// aquele valor no lugar, ou nulo se ele recusa; cada leitura gasta <c>cost</c>. O campo que <paramref name="known"/> (o bloco no cenário, já aceito) escreve não precisa de prova.</summary>
    public string? FirstUnread(JsonNode value, string path, JsonNode? known)
    {
        Fields(known, path);
        _value = value.DeepClone();
        Walk(_value, path, path);
        return _error ?? (Pending().FirstOrDefault() is { } first ? Unknown(first) : null);
    }

    private IEnumerable<string> Pending() => _unread.Where(u => !_known.Contains(u.Key)).Select(u => u.Value.Path);

    private static string Unknown(string path) => $"{path}: campo desconhecido (o motor não lê)";

    /// <summary>Se o pacote tem campos diferentes demais para conferir um a um. Só conta: não chama o motor.</summary>
    public static bool HasTooManyFields(JsonObject blocks)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        bool Fits(JsonNode? node, string field) => node switch
        {
            JsonObject { Count: > 0 } o => o.All(p => Fits(p.Value, $"{field}.{p.Key}")),
            JsonArray list when list.Any(i => i is JsonObject or JsonArray) => list.All(i => Fits(i, $"{field}[]")),
            _ => fields.Add(field) is false || fields.Count <= Budget.MaxFields,
        };
        return !Fits(blocks, "");
    }

    private static string Named(string field, string key) => $"{field}.{(int.TryParse(key, out _) ? "#" : key)}";

    /// <summary>Guarda como conhecido cada campo de <paramref name="node"/>, com o mesmo nome que <see cref="Walk"/> dá.</summary>
    private void Fields(JsonNode? node, string field)
    {
        if (node is JsonObject { Count: > 0 } o)
            foreach (var (key, value) in o) Fields(value, Named(field, key));
        else if (node is JsonArray list && list.Any(i => i is JsonObject or JsonArray))
            foreach (var item in list) Fields(item, $"{field}[]");
        else _known.Add(field);
    }

    /// <summary>A leitura do pacote como veio, só quando o primeiro campo novo aparece.</summary>
    private bool Start()
    {
        if (!budget.Spend(cost)) _error = Budget.Over;
        else _refused = (_before = read(_value)) is null;
        return _before is not null;
    }

    private void Walk(JsonNode? node, string path, string field)
    {
        if (node is JsonObject { Count: > 0 } o)
            foreach (var key in o.Select(p => p.Key).Where(k => !k.StartsWith('_')).ToList())
                Visit(() => o[key], v => o[key] = v, $"{path}.{key}", Named(field, key));
        else if (node is JsonArray list && list.Any(i => i is JsonObject or JsonArray))
            for (int i = 0; i < list.Count; i++)
            {
                int at = i;
                Visit(() => list[at], v => list[at] = v, $"{path}[{at}]", $"{field}[]");
            }
    }

    private void Visit(Func<JsonNode?> get, Action<JsonNode?> set, string path, string field)
    {
        if (_error is not null) return;
        var node = get();
        if (node is JsonObject { Count: > 0 } || node is JsonArray list && list.Any(i => i is JsonObject or JsonArray))
        {
            Walk(node, path, field);
            return;
        }

        if (_known.Contains(field) || _refused) return;
        if (_before is null && !Start()) return;
        var (tries, first) = _unread.GetValueOrDefault(field, (0, path));
        foreach (var other in Others(node))
        {
            if (!budget.Spend(cost))
            {
                _error = Budget.Over;
                break;
            }

            set(other);
            if (read(_value) == _before) continue;
            _known.Add(field);
            break;
        }

        set(node);
        _unread[field] = (tries + 1, first);
        if (_error is not null || _known.Contains(field)) return;
        if (tries + 1 == TriesPerField) _error = Unknown(first);
        else if (Pending().Skip(MaxPending).Any()) _error = $"{Pending().First()}: campo desconhecido (o motor não lê), e há mais de {MaxPending} assim";
    }

    private static IEnumerable<JsonNode?> Others(JsonNode? node)
    {
        // primeiro o tipo errado: quem lê o campo costuma recusar na hora, e a conferência acaba aí
        yield return new JsonArray(new JsonArray(new JsonObject()));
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
