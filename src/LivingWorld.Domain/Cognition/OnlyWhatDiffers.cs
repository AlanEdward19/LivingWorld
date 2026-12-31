using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cognition;

/// <summary>Um bloco de regras gravado só com o que difere do padrão dele: presente e vazio é o padrão, ausente é a regra que o mundo não tem. A tabela inteira em cada
/// arquivo salvo custava mais por pessoa que o estado que a regra guarda.</summary>
public sealed class OnlyWhatDiffers<T> : JsonConverter<T> where T : class, new()
{
    private static readonly T Standard = new();

    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => JsonSerializer.Deserialize<T>(ref reader, options);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var mine = new JsonObject();
        if (!ReferenceEquals(value, Standard))
        {
            var usual = JsonSerializer.SerializeToNode(Standard, options)!.AsObject();
            foreach (var (name, node) in JsonSerializer.SerializeToNode(value, options)!.AsObject())
                if (!usual.TryGetPropertyValue(name, out var same) || !JsonNode.DeepEquals(node, same)) mine[name] = node?.DeepClone();
        }
        mine.WriteTo(writer, options);
    }
}
