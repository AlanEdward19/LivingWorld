using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Hearth;

/// <summary>O fogo, o frio e a luz de uma casa (#189). Inteiros: milésimos de unidade, centésimos de °C. O que está em
/// zero não é gravado: são uma linha por casa e uma por pessoa em cada snapshot (#156).</summary>
public sealed class HouseHearth
{
    public long Household { get; set; }

    /// <summary>O que sobra do feixe aberto e da candeia acesa (milésimos de unidade); o resto está no estoque da casa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int EmberMilli { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int LampMilli { get; set; }

    /// <summary>Lenha que o frio de hoje pede e a que faltou queimar (milésimos).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int NeedMilli { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ShortMilli { get; set; }

    /// <summary>A lenha que queimou hoje; quem grava os dois diz antes o que o frio pede.</summary>
    [JsonIgnore]
    public int BurnedMilli { get => NeedMilli - ShortMilli; set => ShortMilli = NeedMilli - value; }

    /// <summary>Graus abaixo do conforto dentro de casa hoje, a soma do mês e a média do último mês fechado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ChillCenti { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MonthChillCenti { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MonthDays { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int LastChillCenti { get; set; }

    /// <summary>Não tem com que acender a candeia esta noite.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dark { get; set; }

    [JsonIgnore]
    public bool LampOn { get => !Dark; set => Dark = !value; }

    /// <summary>Horas (centésimos) de fiar, tecer e coser já postas na peça de inverno em curso.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SewnCentiHours { get; set; }

    /// <summary>Quem foi à mata catar lenha e em que dia.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Gatherer { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? GatherDay { get; set; }
}

/// <summary>A roupa de inverno de uma pessoa (#189): de que é feita, quem fez, quando, e quanto ainda presta (0–10.000).</summary>
public sealed class WinterGarment
{
    public long Npc { get; set; }
    public int Material { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Maker { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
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

    internal void RemoveHouses(Predicate<HouseHearth> gone)
    {
        if (Houses.RemoveAll(gone) > 0) _houses = null;
    }

    internal void RemoveGarments(Predicate<WinterGarment> gone)
    {
        if (Garments.RemoveAll(gone) > 0) _garments = null;
    }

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
