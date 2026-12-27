using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>A cápsula de quem está a caminho nunca muda, e o registro é gravado várias vezes enquanto um povo inteiro passa (#691): o texto dela se faz uma vez só.</summary>
public sealed class CapsuleOnce : JsonConverter<TravelerCapsule>
{
    private static readonly ConditionalWeakTable<TravelerCapsule, byte[]> Written = [];

    /// <summary>Deixa o texto pronto: quem parte com muitos o faz fora do portão.</summary>
    public static void Prepare(TravelerCapsule capsule) => Written.GetValue(capsule, static c => JsonSerializer.SerializeToUtf8Bytes(c));

    public override TravelerCapsule? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => JsonSerializer.Deserialize<TravelerCapsule>(ref reader);

    public override void Write(Utf8JsonWriter writer, TravelerCapsule value, JsonSerializerOptions options) =>
        writer.WriteRawValue(Written.GetValue(value, static c => JsonSerializer.SerializeToUtf8Bytes(c)), skipInputValidation: true);
}
