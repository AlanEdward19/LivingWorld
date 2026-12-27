using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Serialization;

/// <summary>System.Text.Json só serializa chave de dicionário nativamente pra string/enum —
/// <see cref="RelationshipKey"/> (<c>WorldState.Relationships</c>) precisa do mesmo
/// tratamento que <see cref="ResourceTypeKeyConverter"/> já dá a <c>ResourceType</c>.</summary>
public sealed class RelationshipKeyConverter : JsonConverter<RelationshipKey>
{
    public override RelationshipKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("Só usado como chave de dicionário — ver ReadAsPropertyName.");

    public override void Write(Utf8JsonWriter writer, RelationshipKey value, JsonSerializerOptions options) =>
        throw new NotSupportedException("Só usado como chave de dicionário — ver WriteAsPropertyName.");

    public override RelationshipKey ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var parts = reader.GetString()!.Split(',');
        return new RelationshipKey(new NpcId(long.Parse(parts[0])), new NpcId(long.Parse(parts[1])));
    }

    // Uma chave por relação do mundo a cada gravação: escrita direto em UTF-8, sem um texto por chave (#144).
    public override void WriteAsPropertyName(Utf8JsonWriter writer, RelationshipKey value, JsonSerializerOptions options)
    {
        Span<byte> name = stackalloc byte[41]; // dois Int64 com sinal e a vírgula
        value.From.Value.TryFormat(name, out int from, provider: CultureInfo.InvariantCulture);
        name[from++] = (byte)',';
        value.To.Value.TryFormat(name[from..], out int to, provider: CultureInfo.InvariantCulture);
        writer.WritePropertyName(name[..(from + to)]);
    }
}

/// <summary>Mesma necessidade de <see cref="RelationshipKeyConverter"/>, para a chave
/// <c>(RelationshipEventType, RelationshipAxis)</c> de <see cref="FamilyRules.RelationshipDeltas"/>.</summary>
public sealed class RelationshipDeltaKeyConverter : JsonConverter<(RelationshipEventType Type, RelationshipAxis Axis)>
{
    public override (RelationshipEventType Type, RelationshipAxis Axis) Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("Só usado como chave de dicionário — ver ReadAsPropertyName.");

    public override void Write(
        Utf8JsonWriter writer, (RelationshipEventType Type, RelationshipAxis Axis) value, JsonSerializerOptions options) =>
        throw new NotSupportedException("Só usado como chave de dicionário — ver WriteAsPropertyName.");

    public override (RelationshipEventType Type, RelationshipAxis Axis) ReadAsPropertyName(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var parts = reader.GetString()!.Split(',');
        return (Enum.Parse<RelationshipEventType>(parts[0]), Enum.Parse<RelationshipAxis>(parts[1]));
    }

    public override void WriteAsPropertyName(
        Utf8JsonWriter writer, (RelationshipEventType Type, RelationshipAxis Axis) value, JsonSerializerOptions options) =>
        writer.WritePropertyName($"{value.Type},{value.Axis}");
}
