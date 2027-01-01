namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#226: um tipo de cômodo do cenário (dado, não código). <c>Id</c> é o nome que o cenário dá (sala, quarto, cozinha, oficina...);
/// <c>Uses</c> são os ids de <c>ActionType</c> que o cômodo atende (a mobília cujo ponto de uso atende a uma delas vai para ele);
/// <c>Weight</c> é a proporção da área entre os cômodos da planta; <c>MinCells</c> é o menor tamanho (em células) com que o cômodo existe.
/// <c>MinSide</c> (#251, AD-368): o cômodo cabe um quadrado desse lado (em células): 2 = 3 m × 3 m, onde se anda e se mobília; 0 ou 1 = sem
/// exigência (o de antes, que aceitava uma faixa de 1,5 m). O padrão 0 fica fora do JSON: o mundo gravado antes reconstrói o mesmo hash.</summary>
public sealed record RoomKind(string Id, IReadOnlyList<int> Uses, double Weight = 1, int MinCells = 1,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int MinSide = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RoomFloor? Floor = null)
{
    /// <summary>#1505: a mobília de partida que não diz este cômodo (nem o atende) não vem para cá: o abajur não cai no banheiro.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool OwnOnly { get; init; }
}

/// <summary>#1369: o piso do cômodo (só aparência): o tipo (<see cref="Kinds"/>) e a cor.</summary>
public sealed record RoomFloor(string Kind, string Color)
{
    public static readonly IReadOnlyList<string> Kinds = ["planks", "tiles", "carpet", "plain"];
}

/// <summary>Catálogo de cômodos do cenário: os tipos e, por tipo de prédio (chave "default" ou o id numérico), a lista ordenada de cômodos do térreo
/// (o primeiro é o que a porta da rua abre; os seguintes se encadeiam a partir dele). A chave <c>"&lt;tipo&gt;@up"</c> (ou <c>"default@up"</c>)
/// lista os cômodos dos andares de cima; sem ela o andar é um cômodo só. Nulo no catálogo de objetos = cenário sem cômodos (um cômodo só).</summary>
public sealed record RoomCatalog(IReadOnlyList<RoomKind> Kinds, IReadOnlyDictionary<string, IReadOnlyList<string>> Plans,
    IReadOnlyDictionary<string, BuildingShape>? Shapes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ElevatorFrom = null)
{
    public const string UpperSuffix = "@up";

    /// <summary>#1505: <c>HomesBySize</c>: o que o andar grande tem a mais, em cômodos e móveis. Nulo = a mesma lista em qualquer tamanho.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<HomeGrowth>? Growth { get; init; }

    /// <summary>A regra vale num andar de tantas células com este plano?</summary>
    public static bool Applies(HomeGrowth rule, IReadOnlyList<string> plan, int cells)
    {
        if (cells < rule.FromCells) return false;
        for (int i = 0; i < rule.Has.Count; i++)
            if (!plan.Contains(rule.Has[i])) return false;
        return true;
    }

    /// <summary>Os ids do plano escrito no dado para a chave do andar (<c>""</c>, <c>@up</c>, <c>@each</c>, <c>@top</c>); vazio se não há.</summary>
    public IReadOnlyList<string> WrittenPlan(int buildingTypeId, string suffix) =>
        Plans.TryGetValue(buildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix, out var own) ? own
            : suffix is "" or UpperSuffix && Plans.TryGetValue("default" + suffix, out var any) ? any : [];

    private IReadOnlyList<string> Grown(IReadOnlyList<string> plan, int cells) =>
        Growth is null ? plan : [.. plan, .. Growth.Where(g => Applies(g, plan, cells)).SelectMany(g => g.Rooms)];

    /// <summary>#1369: todo andar de cima igual (<c>"&lt;tipo&gt;@each"</c>: a mesma divisão e a mesma mobília em cada um) e o último diferente (<c>"@top"</c>).</summary>
    public const string EachSuffix = "@each", TopSuffix = "@top";

    /// <summary>#1369: a caixa da escada deste prédio é um elevador (<c>Rooms.elevatorFrom</c>: a partir de quantos andares).</summary>
    public bool HasElevator(int floors) => ElevatorFrom is { } from && floors >= from;

    /// <summary>O plano do andar e o andar que dá a semente da divisão: os iguais entre si usam o do primeiro andar de cima.</summary>
    public (IReadOnlyList<RoomKind> Plan, int Seed) PlanOf(int buildingTypeId, int floor, int floors, int cells = 0)
    {
        string type = buildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (floor > 0 && floor == floors - 1 && floor > 1 && Plans.TryGetValue(type + TopSuffix, out var top)) return (Named(Grown(top, cells)), floor);
        if (floor > 0 && Plans.TryGetValue(type + EachSuffix, out var each)) return (Named(Grown(each, cells)), 1);
        return (Growth is null ? PlanFor(buildingTypeId, floor) : Named(Grown(WrittenPlan(buildingTypeId, floor > 0 ? UpperSuffix : ""), cells)), floor);
    }

    private List<RoomKind> Named(IReadOnlyList<string> ids)
    {
        var list = new List<RoomKind>(ids.Count);
        foreach (var id in ids)
            foreach (var kind in Kinds)
                if (kind.Id == id) { list.Add(kind); break; }
        return list;
    }

    /// <summary>A chave sem o sufixo de andar.</summary>
    public static string TypeOf(string key)
    {
        foreach (var suffix in (ReadOnlySpan<string>)[UpperSuffix, EachSuffix, TopSuffix])
            if (key.EndsWith(suffix, StringComparison.Ordinal)) return key[..^suffix.Length];
        return key;
    }

    /// <summary>O tamanho da planta que o cenário declara para o tipo de prédio (<c>Rooms.shapes</c>, chave = id do tipo); nulo = o de sempre.</summary>
    public BuildingShape? ShapeFor(int buildingTypeId) =>
        Shapes is not null && Shapes.TryGetValue(buildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture), out var shape) ? shape : null;

    /// <summary>Os cômodos do prédio nesse andar, na ordem do plano; vazio = sem divisão (um cômodo só).</summary>
    public IReadOnlyList<RoomKind> PlanFor(int buildingTypeId, int floor)
    {
        string suffix = floor > 0 ? UpperSuffix : "";
        string key = buildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix;
        if (!Plans.TryGetValue(key, out var ids) && !Plans.TryGetValue("default" + suffix, out ids)) return [];
        var list = new List<RoomKind>(ids.Count);
        foreach (var id in ids)
            foreach (var kind in Kinds)
                if (kind.Id == id) { list.Add(kind); break; }
        return list;
    }
}

/// <summary>#1505: num andar com todos os cômodos de <see cref="Has"/> e a partir de <see cref="FromCells"/> células, entram mais estes cômodos e estes móveis; com <see cref="Every"/>, os móveis
/// entram outra vez a cada tantas células a mais. As regras que valem somam.</summary>
public sealed record HomeGrowth(string Id, IReadOnlyList<string> Has, int FromCells, IReadOnlyList<string> Rooms, IReadOnlyList<string> Furniture, int Every = 0)
{
    /// <summary>Quantas vezes, no máximo, a mesma regra repete os móveis dela.</summary>
    public const int MaxTimes = 8;

    /// <summary>Os móveis que a regra dá a um andar deste tamanho.</summary>
    public IEnumerable<string> FurnitureFor(int cells)
    {
        int times = Every > 0 ? Math.Min(MaxTimes, 1 + (cells - FromCells) / Every) : 1;
        for (int i = 0; i < times; i++)
            foreach (var id in Furniture) yield return id;
    }
}
