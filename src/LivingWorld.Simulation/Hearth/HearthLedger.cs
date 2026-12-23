using System.Text.Json;
using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Hearth;

/// <summary>O fogo, o frio e a luz de uma casa (#189). Inteiros: milésimos de unidade, centésimos de °C. É gravada
/// só pelos valores, na ordem abaixo: há uma linha por casa em cada snapshot (#156), e campo novo entra no fim.</summary>
[JsonConverter(typeof(HouseRowConverter))]
public sealed class HouseHearth
{
    public long Household { get; set; }

    /// <summary>O que sobra do feixe aberto e da candeia acesa (milésimos de unidade); o resto está no estoque da casa.</summary>
    public int EmberMilli { get; set; }
    public int LampMilli { get; set; }

    /// <summary>Lenha que o frio de hoje pede e a que queimou (milésimos).</summary>
    public int NeedMilli { get; set; }
    public int BurnedMilli { get; set; }

    /// <summary>Graus abaixo do conforto dentro de casa hoje, a soma do mês e a média do último mês fechado.</summary>
    public int ChillCenti { get; set; }
    public int MonthChillCenti { get; set; }
    public int MonthDays { get; set; }
    public int LastChillCenti { get; set; }

    /// <summary>Tem com que acender a candeia esta noite.</summary>
    public bool LampOn { get; set; }

    /// <summary>Horas (centésimos) de fiar, tecer e coser já postas na peça de inverno em curso.</summary>
    public int SewnCentiHours { get; set; }

    /// <summary>Quem foi à mata catar lenha e em que dia.</summary>
    public long Gatherer { get; set; }
    public long GatherDay { get; set; } = -1;
}

/// <summary>A roupa de inverno de uma pessoa (#189): de que é feita, quem fez, quando, e quanto ainda presta (0–10.000).</summary>
[JsonConverter(typeof(GarmentRowConverter))]
public sealed class WinterGarment
{
    public long Npc { get; set; }
    public int Material { get; set; }
    public long Maker { get; set; }
    public long MadeDay { get; set; }
    public int Condition { get; set; } = 10_000;
}

/// <summary>A mata de uma cidade e a encomenda de lenha dela (#189).</summary>
public sealed class CityWoods
{
    public Guid City { get; set; }
    public double Hectares { get; set; }

    /// <summary>Lenha em pé, em milésimos de unidade.</summary>
    public long StandingMilli { get; set; }

    /// <summary>O que falta às casas da cidade para o estoque que procuram ter (unidades) e o que elas queimam por dia agora (milésimos).</summary>
    public long OrderUnits { get; set; }
    public long DailyNeedMilli { get; set; }
    public long LampOrderUnits { get; set; }
    public long FibreOrderUnits { get; set; }
}

/// <summary>O livro da casa aquecida (#189): uma linha por casa, por peça de roupa de inverno (em ordem de id) e por cidade.</summary>
public sealed class HearthLedger
{
    /// <summary>Último dia passado; −1 antes do primeiro.</summary>
    public long Day { get; set; } = -1;
    public List<HouseHearth> Houses { get; set; } = [];
    public List<WinterGarment> Garments { get; set; } = [];
    public List<CityWoods> Cities { get; set; } = [];

    private Dictionary<long, HouseHearth>? _houses;
    private Dictionary<long, WinterGarment>? _garments;
    private Dictionary<Guid, CityWoods>? _cities;

    public HouseHearth? House(long household) => (_houses ??= Houses.ToDictionary(h => h.Household)).GetValueOrDefault(household);
    public WinterGarment? GarmentOf(long npc) => (_garments ??= Garments.ToDictionary(g => g.Npc)).GetValueOrDefault(npc);
    public CityWoods? City(Guid city) => (_cities ??= Cities.ToDictionary(c => c.City)).GetValueOrDefault(city);

    internal HouseHearth HouseOrNew(long household)
    {
        if (House(household) is { } known) return known;
        var row = new HouseHearth { Household = household };
        Insert(Houses, row, static r => r.Household);
        _houses![household] = row;
        return row;
    }

    internal CityWoods AddCity(CityWoods row)
    {
        Cities.Add(row); // na ordem em que a cidade apareceu
        _cities = null;
        return row;
    }

    internal void Dress(WinterGarment garment)
    {
        if (GarmentOf(garment.Npc) is { } old) Garments.Remove(old);
        Insert(Garments, garment, static g => g.Npc);
        _garments![garment.Npc] = garment;
    }

    internal void RemoveHouses(Predicate<HouseHearth> gone) => Remove(Houses, _houses, gone, static r => r.Household);

    internal void RemoveGarments(Predicate<WinterGarment> gone) => Remove(Garments, _garments, gone, static g => g.Npc);

    /// <summary>Tira da lista e do índice o que saiu: uma morte não refaz o índice de todos.</summary>
    private static void Remove<T>(List<T> list, Dictionary<long, T>? index, Predicate<T> gone, Func<T, long> key) => list.RemoveAll(row =>
    {
        if (!gone(row)) return false;
        index?.Remove(key(row));
        return true;
    });

    private static void Insert<T>(List<T> list, T row, Func<T, long> key)
    {
        int at = list.Count;
        long id = key(row);
        if (at > 0 && key(list[at - 1]) > id) // quase sempre entra no fim (id novo é o maior)
        {
            int lo = 0;
            while (lo < at)
            {
                int mid = (lo + at) / 2;
                if (key(list[mid]) < id) lo = mid + 1; else at = mid;
            }
        }
        list.Insert(at, row);
    }
}

/// <summary>Uma linha gravada como lista de inteiros na ordem dos campos; o que faltar no fim (mundo salvo antes do campo) fica no padrão.</summary>
internal abstract class RowConverter<T>(int fields) : JsonConverter<T>
{
    protected abstract void Fill(T row, Span<long> values);
    protected abstract T Row(ReadOnlySpan<long> values, int count);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        Span<long> values = stackalloc long[fields];
        Fill(value, values);
        writer.WriteStartArray();
        foreach (long v in values) writer.WriteNumberValue(v);
        writer.WriteEndArray();
    }

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"{typeof(T).Name}: a linha é uma lista de inteiros");
        Span<long> values = stackalloc long[fields];
        values.Clear();
        int count = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (count >= fields) throw new JsonException($"{typeof(T).Name}: mais de {fields} campos");
            values[count++] = reader.GetInt64();
        }
        return Row(values, count);
    }
}

internal sealed class HouseRowConverter() : RowConverter<HouseHearth>(13)
{
    protected override void Fill(HouseHearth h, Span<long> v)
    {
        (v[0], v[1], v[2], v[3], v[4]) = (h.Household, h.EmberMilli, h.LampMilli, h.NeedMilli, h.BurnedMilli);
        (v[5], v[6], v[7], v[8]) = (h.ChillCenti, h.MonthChillCenti, h.MonthDays, h.LastChillCenti);
        (v[9], v[10], v[11], v[12]) = (h.LampOn ? 1 : 0, h.SewnCentiHours, h.Gatherer, h.GatherDay);
    }

    protected override HouseHearth Row(ReadOnlySpan<long> v, int count) => new()
    {
        Household = v[0],
        EmberMilli = (int)v[1],
        LampMilli = (int)v[2],
        NeedMilli = (int)v[3],
        BurnedMilli = (int)v[4],
        ChillCenti = (int)v[5],
        MonthChillCenti = (int)v[6],
        MonthDays = (int)v[7],
        LastChillCenti = (int)v[8],
        LampOn = v[9] != 0,
        SewnCentiHours = (int)v[10],
        Gatherer = v[11],
        GatherDay = count > 12 ? v[12] : -1,
    };
}

internal sealed class GarmentRowConverter() : RowConverter<WinterGarment>(5)
{
    protected override void Fill(WinterGarment g, Span<long> v) =>
        (v[0], v[1], v[2], v[3], v[4]) = (g.Npc, g.Material, g.Maker, g.MadeDay, g.Condition);

    protected override WinterGarment Row(ReadOnlySpan<long> v, int count) => new()
    { Npc = v[0], Material = (int)v[1], Maker = v[2], MadeDay = v[3], Condition = (int)v[4] };
}
