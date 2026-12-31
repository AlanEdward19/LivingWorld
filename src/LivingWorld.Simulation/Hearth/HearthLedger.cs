using System.Text.Json;
using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Hearth;

/// <summary>O fogo, o frio e a luz de uma casa (#189). Inteiros: milésimos de unidade, centésimos de °C. É gravada
/// só pelos valores, na ordem abaixo (<see cref="HouseRowsConverter"/>): há uma linha por casa em cada snapshot (#156), e campo novo entra no fim.</summary>
public sealed class HouseHearth
{
    public long Household { get; set; }

    /// <summary>O que sobra do feixe aberto e da candeia acesa (milésimos de unidade); o resto está no estoque da casa.</summary>
    public int EmberMilli { get; set; }
    public int LampMilli { get; set; }

    /// <summary>Lenha que o frio de hoje pede e a que queimou (milésimos).</summary>
    public int NeedMilli { get; set; }
    public int BurnedMilli
    {
        get => _burnedMilli;
        set
        {
            if (value > 0 != _burnedMilli > 0) Ledger?.LightChanged();
            _burnedMilli = value;
        }
    }

    /// <summary>Graus abaixo do conforto dentro de casa hoje, a soma do mês e a média do último mês fechado.</summary>
    public int ChillCenti { get; set; }
    public int MonthChillCenti { get; set; }
    public int MonthDays { get; set; }
    public int LastChillCenti { get; set; }

    /// <summary>Tem com que acender a candeia esta noite.</summary>
    public bool LampOn
    {
        get => _lampOn;
        set
        {
            if (value != _lampOn) Ledger?.LightChanged();
            _lampOn = value;
        }
    }

    private int _burnedMilli;
    private bool _lampOn;
    /// <summary>O livro em que a linha está, para avisar que a luz da casa mudou (quem já a leu lê de novo).</summary>
    internal HearthLedger? Ledger;

    /// <summary>Horas (centésimos) de fiar, tecer e coser já postas na peça de inverno em curso.</summary>
    public int SewnCentiHours { get; set; }

    /// <summary>Quem foi hoje à mata catar lenha e em que dia (0 e −1: ninguém).</summary>
    public long Gatherer { get; set; }
    public long GatherDay
    {
        get => _gatherDay;
        set
        {
            if (value != _gatherDay) Ledger?.GatherersChanged();
            _gatherDay = value;
        }
    }

    private long _gatherDay = -1;
}

/// <summary>A roupa de inverno de uma pessoa (#189): de que é feita e quanto ainda presta (0–10.000). Quem fez e quando
/// estão no evento <c>WinterGarmentMade</c>.</summary>
public sealed class WinterGarment
{
    public long Npc { get; set; }
    public int Material { get; set; }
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

    /// <summary>A encomenda de lenha da estação (a média do último mês, em milésimos): é por ela, e não pela de hoje, que se contrata e se larga
    /// o ofício. A de hoje muda com o frio de cada dia, e por ela o pátio trocava de gente toda semana.</summary>
    public long SeasonOrderMilli { get; set; }
}

/// <summary>O livro da casa aquecida (#189): uma linha por casa, por peça de roupa de inverno (em ordem de id) e por cidade.</summary>
public sealed class HearthLedger
{
    /// <summary>Último dia passado; −1 antes do primeiro.</summary>
    public long Day { get; set; } = -1;
    [JsonConverter(typeof(HouseRowsConverter))] public List<HouseHearth> Houses { get; set; } = [];
    [JsonConverter(typeof(GarmentRowsConverter))] public List<WinterGarment> Garments { get; set; } = [];
    public List<CityWoods> Cities { get; set; } = [];

    private Dictionary<long, HouseHearth>? _houses;
    private Dictionary<long, WinterGarment>? _garments;
    private Dictionary<Guid, CityWoods>? _cities;

    /// <summary>Quantas vezes a luz de alguma casa mudou neste livro: quem guardou a luz da sua confere só este número (não é gravado).</summary>
    internal int LightVersion { get; private set; }
    internal void LightChanged() => LightVersion++;

    /// <summary>#189 (custo): um bit por pessoa que foi à mata catar lenha em <see cref="_gatherersDay"/>. São poucas, e a decisão pergunta de cada uma a cada despertar: sem o
    /// bit a resposta é não, sem procurar a casa. Só memória.</summary>
    private ulong[] _gatherers = [];
    private long _gatherersDay = long.MinValue;
    internal void GatherersChanged() => _gatherersDay = long.MinValue;

    /// <summary>A pessoa pode ter ido à mata catar lenha em <paramref name="day"/> (a linha da casa dela confirma); falso: não foi.</summary>
    internal bool MayGather(long npc, long day)
    {
        if (_gatherersDay != day) ReadGatherers(day);
        return (ulong)(npc >> 6) < (ulong)_gatherers.Length && (_gatherers[npc >> 6] >> (int)(npc & 63) & 1) != 0;
    }

    private void ReadGatherers(long day)
    {
        _houses ??= Index(); // as linhas avisam ao livro quando alguém sai
        Array.Clear(_gatherers);
        foreach (var house in Houses)
        {
            if (house.GatherDay != day || house.Gatherer < 0) continue;
            int word = checked((int)(house.Gatherer >> 6));
            if (word >= _gatherers.Length) Array.Resize(ref _gatherers, Math.Max(word + 1, _gatherers.Length * 2));
            _gatherers[word] |= 1UL << (int)(house.Gatherer & 63);
        }
        _gatherersDay = day;
    }

    public HouseHearth? House(long household) => (_houses ??= Index()).GetValueOrDefault(household);

    private Dictionary<long, HouseHearth> Index()
    {
        foreach (var row in Houses) row.Ledger = this;
        return Houses.ToDictionary(h => h.Household);
    }

    public WinterGarment? GarmentOf(long npc) => (_garments ??= Garments.ToDictionary(g => g.Npc)).GetValueOrDefault(npc);
    public CityWoods? City(Guid city) => (_cities ??= Cities.ToDictionary(c => c.City)).GetValueOrDefault(city);

    internal HouseHearth HouseOrNew(long household)
    {
        if (House(household) is { } known) return known;
        var row = new HouseHearth { Household = household, Ledger = this };
        Insert(Houses, row, static r => r.Household);
        _houses![household] = row;
        LightChanged(); // a casa sem linha tem luz; a linha nova começa sem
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

    internal void RemoveHouses(Predicate<HouseHearth> gone)
    {
        int before = Houses.Count;
        Remove(Houses, _houses, gone, static r => r.Household);
        if (Houses.Count != before) LightChanged();
    }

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

/// <summary>As linhas de uma tabela, cada uma como a lista dos seus inteiros, na ordem dos campos. O número da casa ou da pessoa vai
/// como a diferença para a linha de cima: com o mundo velho os números têm cada vez mais dígitos, e a distância entre dois vivos não
/// cresce (#156). O que está no padrão no fim da linha não é gravado; o que faltar ao ler (mundo salvo antes do campo) fica no padrão.</summary>
internal abstract class RowsConverter<T>(int fields) : JsonConverter<List<T>>
{
    /// <summary>Os campos da linha; o primeiro é o número da casa ou da pessoa.</summary>
    protected abstract void Fill(T row, Span<long> values);
    protected abstract void Defaults(Span<long> values);
    protected abstract T Row(ReadOnlySpan<long> values);

    public override void Write(Utf8JsonWriter writer, List<T> rows, JsonSerializerOptions options)
    {
        Span<long> values = stackalloc long[fields], usual = stackalloc long[fields];
        Defaults(usual);
        long above = 0;
        writer.WriteStartArray();
        foreach (var row in rows)
        {
            Fill(row, values);
            (values[0], above) = (values[0] - above, values[0]);
            int length = fields;
            while (length > 1 && values[length - 1] == usual[length - 1]) length--;
            writer.WriteStartArray();
            for (int i = 0; i < length; i++) writer.WriteNumberValue(values[i]);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"{typeof(T).Name}: as linhas são uma lista");
        var rows = new List<T>();
        Span<long> values = stackalloc long[fields];
        long above = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException($"{typeof(T).Name}: a linha é uma lista de inteiros");
            Defaults(values);
            int count = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (count >= fields) throw new JsonException($"{typeof(T).Name}: mais de {fields} campos");
                values[count++] = reader.GetInt64();
            }
            above = values[0] += above;
            rows.Add(Row(values));
        }
        return rows;
    }
}

internal sealed class HouseRowsConverter() : RowsConverter<HouseHearth>(13)
{
    protected override void Defaults(Span<long> v)
    {
        v.Clear();
        v[12] = -1;
    }

    protected override void Fill(HouseHearth h, Span<long> v)
    {
        (v[0], v[1], v[2], v[3], v[4]) = (h.Household, h.EmberMilli, h.LampMilli, h.NeedMilli, h.BurnedMilli);
        (v[5], v[6], v[7], v[8]) = (h.ChillCenti, h.MonthChillCenti, h.MonthDays, h.LastChillCenti);
        (v[9], v[10], v[11], v[12]) = (h.LampOn ? 1 : 0, h.SewnCentiHours, h.Gatherer, h.GatherDay);
    }

    protected override HouseHearth Row(ReadOnlySpan<long> v) => new()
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
        GatherDay = v[12],
    };
}

internal sealed class GarmentRowsConverter() : RowsConverter<WinterGarment>(3)
{
    protected override void Defaults(Span<long> v) => (v[0], v[1], v[2]) = (0, 0, 10_000);

    protected override void Fill(WinterGarment g, Span<long> v) => (v[0], v[1], v[2]) = (g.Npc, g.Material, g.Condition);

    protected override WinterGarment Row(ReadOnlySpan<long> v) => new() { Npc = v[0], Material = (int)v[1], Condition = (int)v[2] };
}
