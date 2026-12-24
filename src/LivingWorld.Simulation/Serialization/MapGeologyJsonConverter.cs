using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography.Relief;

namespace LivingWorld.Simulation.Serialization;

/// <summary>#308: o save guarda só a <see cref="ReliefSpec"/> (regras, lugar, semente e âncoras); as alturas e o subsolo por célula são
/// função pura dela e renascem iguais ao carregar.</summary>
public sealed class MapGeologyJsonConverter : JsonConverter<MapGeology>
{
    public override MapGeology? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<ReliefSpec>(ref reader, options) is { } spec ? new MapGeology(spec) : null;

    public override void Write(Utf8JsonWriter writer, MapGeology value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Spec, options);
}
