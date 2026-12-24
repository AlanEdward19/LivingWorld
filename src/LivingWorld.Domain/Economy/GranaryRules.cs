using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Economy;

/// <summary>Guardar ou vender (#167): depois da semeadura, quem é dono do celeiro olha as safras de que se lembra, o que o grão pode valer no ano que
/// vem e o que custa guardá-lo, e decide quanto passa da próxima colheita. O resto vai à venda. Bloco <c>Granary</c> opcional do cenário; ausente,
/// o celeiro acumula tudo, como antes. Fontes e o que é escolhido em <c>docs/domain/granary.md</c>.</summary>
public sealed record GranaryRules
{
    /// <summary>O que custa ter o grão parado um ano, além da perda do celeiro (dinheiro empatado, casa, vigia): parte do valor.</summary>
    public double CarryCostPerYear { get; init; } = 0.3;

    /// <summary>Quantas safras o lugar lembra.</summary>
    public int MemoryYears { get; init; } = 10;

    /// <summary>O que os velhos contam: safras de antes, em milésimos da normal. Pesa como as lembradas e some no meio delas.</summary>
    public IReadOnlyList<int> Folklore { get; init; } = [1000, 1150, 850, 1000, 600];

    /// <summary>Quanto o dono mais prudente (consciencioso) dá a mais, e o mais descuidado a menos, ao grão guardado.</summary>
    public double PrudenceSpan { get; init; } = 0.2;

    /// <summary>Teto do que se guarda além da próxima colheita, em anos de comida da cidade.</summary>
    public double MaxKeepYears { get; init; } = 2;

    /// <summary>A casa com moeda sobrando compra grão para a tulha dela até tantos dias de comida, e deixa no bolso o de tantos outros.</summary>
    public int HomeStoreDays { get; init; } = 30;
    public int HomeCushionDays { get; init; } = 60;

    /// <summary>O primeiro problema, com o nome do campo; nulo = pode usar.</summary>
    public string? Problem()
    {
        if (!double.IsFinite(CarryCostPerYear) || CarryCostPerYear is < 0 or >= 1) return "CarryCostPerYear: deve ficar em 0..1 (sem o 1)";
        if (MemoryYears is < 1 or > 50) return "MemoryYears: deve ficar em 1..50";
        if (Folklore is null || Folklore.Count > 50 || Folklore.Any(f => f is < 0 or > 5000)) return "Folklore: até 50 safras de 0..5000 milésimos";
        if (!double.IsFinite(PrudenceSpan) || PrudenceSpan is < 0 or > 1) return "PrudenceSpan: deve ficar em 0..1";
        if (!double.IsFinite(MaxKeepYears) || MaxKeepYears is < 0 or > 10) return "MaxKeepYears: deve ficar em 0..10";
        if (HomeStoreDays is < 0 or > 720) return "HomeStoreDays: deve ficar em 0..720";
        if (HomeCushionDays is < 0 or > 720) return "HomeCushionDays: deve ficar em 0..720";
        return null;
    }

    /// <summary>No mundo salvo os valores vão em lista, na ordem dos campos: a regra é a mesma para a vila inteira e com os nomes pesava mais de 1 byte
    /// por pessoa. Lê também a forma com nomes (a do cenário).</summary>
    internal sealed class Compact : JsonConverter<GranaryRules>
    {
        public override GranaryRules? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) return JsonSerializer.Deserialize<GranaryRules>(ref reader, options);
            var v = JsonNode.Parse(ref reader)!.AsArray();
            return new GranaryRules
            {
                CarryCostPerYear = (double)v[0]!,
                MemoryYears = (int)v[1]!,
                PrudenceSpan = (double)v[2]!,
                MaxKeepYears = (double)v[3]!,
                HomeStoreDays = (int)v[4]!,
                HomeCushionDays = (int)v[5]!,
                Folklore = [.. v.Skip(6).Select(x => (int)x!)],
            };
        }

        public override void Write(Utf8JsonWriter writer, GranaryRules value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.CarryCostPerYear);
            writer.WriteNumberValue(value.MemoryYears);
            writer.WriteNumberValue(value.PrudenceSpan);
            writer.WriteNumberValue(value.MaxKeepYears);
            writer.WriteNumberValue(value.HomeStoreDays);
            writer.WriteNumberValue(value.HomeCushionDays);
            foreach (int harvest in value.Folklore) writer.WriteNumberValue(harvest);
            writer.WriteEndArray();
        }
    }
}
