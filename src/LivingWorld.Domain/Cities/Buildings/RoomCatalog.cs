namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#226: um tipo de cômodo do cenário (dado, não código). <c>Id</c> é o nome que o cenário dá (sala, quarto, cozinha, oficina...);
/// <c>Uses</c> são os ids de <c>ActionType</c> que o cômodo atende (a mobília cujo ponto de uso atende a uma delas vai para ele);
/// <c>Weight</c> é a proporção da área entre os cômodos da planta; <c>MinCells</c> é o menor tamanho (em células) com que o cômodo existe.
/// <c>MinSide</c> (#251, AD-368): o cômodo cabe um quadrado desse lado (em células): 2 = 3 m × 3 m, onde se anda e se mobília; 0 ou 1 = sem
/// exigência (o de antes, que aceitava uma faixa de 1,5 m). O padrão 0 fica fora do JSON: o mundo gravado antes reconstrói o mesmo hash.</summary>
public sealed record RoomKind(string Id, IReadOnlyList<int> Uses, double Weight = 1, int MinCells = 1,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int MinSide = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RoomFloor? Floor = null);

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

    /// <summary>#1369: todo andar de cima igual (<c>"&lt;tipo&gt;@each"</c>: a mesma divisão e a mesma mobília em cada um) e o último diferente (<c>"@top"</c>).</summary>
    public const string EachSuffix = "@each", TopSuffix = "@top";

    /// <summary>#1369: a caixa da escada deste prédio é um elevador (<c>Rooms.elevatorFrom</c>: a partir de quantos andares).</summary>
    public bool HasElevator(int floors) => ElevatorFrom is { } from && floors >= from;

    /// <summary>O plano do andar e o andar que dá a semente da divisão: os iguais entre si usam o do primeiro andar de cima.</summary>
    public (IReadOnlyList<RoomKind> Plan, int Seed) PlanOf(int buildingTypeId, int floor, int floors)
    {
        string type = buildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (floor > 0 && floor == floors - 1 && floor > 1 && Plans.TryGetValue(type + TopSuffix, out var top)) return (Named(top), floor);
        if (floor > 0 && Plans.TryGetValue(type + EachSuffix, out var each)) return (Named(each), 1);
        return (PlanFor(buildingTypeId, floor), floor);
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
