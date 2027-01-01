using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Uma cultura do mundo (#115): de qual veio e onde nasceu (nulos = existe desde o começo) e a referência, o perfil que
/// define o povo e que acompanha devagar as cidades dele.</summary>
public sealed class CultureRecord
{
    public int Id { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Parent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? City { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? FoundedAtTick { get; set; }
    public int[] Reference { get; set; } = [];
}

/// <summary>O que a cidade viveu desde a última virada de ano, somado por eixo (unidades de <c>CultureModel</c>): <see cref="People"/>
/// conta por 100 moradores, <see cref="Whole"/> conta inteiro (o surto é da cidade).</summary>
public sealed class CityExperience
{
    public Guid City { get; set; }
    public int[] People { get; set; } = [];
    public int[] Whole { get; set; } = [];

    /// <summary>O evento do ano que mais empurrou, em cada conta (0 = nenhum), e quanto empurrou.</summary>
    public long PeopleEvent { get; set; }
    public int PeoplePush { get; set; }
    public long WholeEvent { get; set; }
    public int WholePush { get; set; }

    internal void Mark(bool whole, long evt, int push)
    {
        if (push > (whole ? WholePush : PeoplePush))
            if (whole) (WholeEvent, WholePush) = (evt, push);
            else (PeopleEvent, PeoplePush) = (evt, push);
    }
}

/// <summary>Livro das culturas do mundo (#115). Culturas em ordem de id; experiências na ordem em que as cidades as viveram.</summary>
public sealed class CultureLedger
{
    public List<CultureRecord> Cultures { get; set; } = [];
    public List<CityExperience> Year { get; set; } = [];

    /// <summary>#61: as ideologias do mundo, vivas e acabadas, na ordem em que nasceram. Nulo = nenhuma nasceu ainda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Ideology>? Ideologies { get; set; }

    /// <summary>Os valores com que cada adepto decide (<see cref="CultureMechanic.ActingValuesOf"/>): derivado, nunca guardado. Nulo = refazer.</summary>
    [JsonIgnore] internal Dictionary<long, int[]>? Acting { get; set; }

    /// <summary>#1226: o que cada um acha dos outros povos, por pessoa e povo. Nulo = ninguém tem opinião.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PeopleOpinion>? Opinions { get; set; }

    /// <summary>#1226: quem, desde a última virada de ano, viu acabar o caso em que acusava alguém de outro povo (uma linha por crime). Nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PeopleBlame>? Blames { get; set; }

    /// <summary><see cref="Opinions"/> por chave: derivado, nunca guardado. Nulo = refazer.</summary>
    [JsonIgnore] internal Dictionary<(long Npc, int People), int>? OpinionIndex { get; set; }

    public CultureRecord? Find(int id)
    {
        foreach (var c in Cultures) if (c.Id == id) return c;
        return null;
    }

    internal CultureRecord Ensure(int id, Func<int, int[]> initial)
    {
        if (Find(id) is { } known) return known;
        var record = new CultureRecord { Id = id, Reference = initial(id) };
        int at = Cultures.FindIndex(c => c.Id > id);
        Cultures.Insert(at < 0 ? Cultures.Count : at, record);
        return record;
    }

    internal CityExperience ExperienceOf(Guid city, int axes)
    {
        foreach (var e in Year) if (e.City == city) return e;
        var created = new CityExperience { City = city, People = new int[axes], Whole = new int[axes] };
        Year.Add(created);
        return created;
    }

    /// <summary>A cultura de que <paramref name="id"/> descende, na raiz: quem se separa segue falando a língua dela.</summary>
    internal int RootOf(int id)
    {
        while (Find(id)?.Parent is { } parent) id = parent;
        return id;
    }
}
