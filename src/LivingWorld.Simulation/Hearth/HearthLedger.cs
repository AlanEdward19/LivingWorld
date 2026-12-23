namespace LivingWorld.Simulation.Hearth;

/// <summary>O fogo, o frio e a luz de uma casa (#189). Inteiros: milésimos de unidade, centésimos de °C.</summary>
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

    internal CityWoods CityOrNew(Guid city, Func<CityWoods> make)
    {
        if (City(city) is { } known) return known;
        var row = make();
        Cities.Add(row); // na ordem em que a cidade apareceu
        _cities![city] = row;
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
