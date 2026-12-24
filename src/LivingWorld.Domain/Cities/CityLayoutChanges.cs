using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace LivingWorld.Domain.Cities;

/// <summary>#1025: a planta que o mundo novo grava (#860), só no que difere da referência em <c>layout-reference.json</c> (o padrão de 24/12/2026).
/// A referência é congelada: nunca editar, ou todo mundo salvo assim muda de planta. O padrão do código pode mudar que o mundo reaberto continua com
/// a planta com que nasceu: o que mudou vai gravado. Campo criado depois dela não está aqui: no mundo que já existia vale o valor inicial do campo,
/// como em todo mundo salvo antes dele, e no novo ele vai gravado.</summary>
internal static class CityLayoutChanges
{
    // Todo campo aparece, também o nulo e o zero que o gravado omite: a diferença diz quando um campo da referência fica nulo
    private static readonly JsonSerializerOptions EveryField = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { static type => { foreach (var field in type.Properties) if (field.Get is not null) field.ShouldSerialize = static (_, _) => true; } },
        },
    };

    private static readonly string Reference = ReadReference();

    private static string ReadReference()
    {
        using var stream = typeof(CityLayoutChanges).Assembly.GetManifestResourceStream("city.layout-reference.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static JsonObject Frozen() => JsonNode.Parse(Reference)!.AsObject();

    private static readonly ConditionalWeakTable<CityLayoutRules, object> Written = [];

    /// <summary>Os campos diferentes, aninhados como na planta; nulo = não dá para reconstruir a planta só com eles (grava-se inteira).</summary>
    public static JsonElement? Of(CityLayoutRules layout) =>
        Written.GetValue(layout, static rules => Compute(rules) is { } changes ? changes : NoChanges) is JsonElement known ? known : null;

    private static readonly object NoChanges = new();

    private static object? Compute(CityLayoutRules layout)
    {
        var whole = Fields(layout);
        var changes = Difference(Frozen(), whole);
        return JsonNode.DeepEquals(Fields(Apply(changes)), whole) ? JsonSerializer.SerializeToElement(changes) : null;
    }

    public static CityLayoutRules Apply(JsonElement changes) => Apply(JsonObject.Create(changes)!);

    private static CityLayoutRules Apply(JsonObject changes)
    {
        var whole = Frozen();
        Merge(whole, changes);
        return whole.Deserialize<CityLayoutRules>(EveryField)!;
    }

    private static JsonObject Fields(CityLayoutRules layout) => JsonSerializer.SerializeToNode(layout, EveryField)!.AsObject();

    private static JsonObject Difference(JsonObject from, JsonObject to)
    {
        var changes = new JsonObject();
        foreach (var (name, value) in to)
        {
            if (JsonNode.DeepEquals(from[name], value)) continue;
            changes[name] = from[name] is JsonObject before && value is JsonObject after ? Difference(before, after) : value?.DeepClone();
        }

        return changes;
    }

    private static void Merge(JsonObject into, JsonObject changes)
    {
        foreach (var (name, value) in changes)
            if (into[name] is JsonObject part && value is JsonObject inner) Merge(part, inner);
            else into[name] = value?.DeepClone();
    }
}
