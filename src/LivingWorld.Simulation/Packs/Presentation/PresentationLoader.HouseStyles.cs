using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#1505: um gosto de casa. <see cref="Pieces"/>: a cor por material (<c>wood</c>) ou por modelo e material (<c>sofa.fabric</c>, que vence); <see cref="Floors"/> e <see cref="Walls"/>: por tipo de
/// cômodo.</summary>
public sealed record PresentationHouseStyle(string Id, IReadOnlyDictionary<string, string> Pieces, IReadOnlyDictionary<string, RoomFloor> Floors, IReadOnlyDictionary<string, string> Walls);

public static partial class PresentationLoader
{
    public const int MaxHouseStyles = 40;

    internal static IReadOnlyList<PresentationHouseStyle> HouseStylesOf(JsonNode? node, string at)
    {
        var styles = List(node, at, MaxHouseStyles, HouseStyle);
        Unique(styles.Select(s => s.Id), at);
        return styles;
    }

    private static PresentationHouseStyle HouseStyle(JsonObject o, string at)
    {
        Only(o, at, "id", "pieces", "floors", "walls");
        return new(Id(o, at, "id"), Table(o["pieces"], $"{at}.pieces", ColorOf), Table(o["floors"], $"{at}.floors", (f, where) =>
        {
            if (f is not JsonObject floor) throw new Invalid($"{where}: {{kind, color}}");
            Only(floor, where, "kind", "color");
            return new RoomFloor(OneOf(floor, "kind", where, RoomFloor.Kinds, null), ColorOf(floor["color"], $"{where}.color"));
        }), Table(o["walls"], $"{at}.walls", ColorOf));
    }

    private static Dictionary<string, T> Table<T>(JsonNode? node, string at, Func<JsonNode?, string, T> read)
    {
        var table = new Dictionary<string, T>(StringComparer.Ordinal);
        if (node is null) return table;
        if (node is not JsonObject { Count: <= 40 } given) throw new Invalid($"{at}: objeto com até 40 campos");
        foreach (var (key, value) in given) table[key] = read(value, $"{at}.{key}");
        return table;
    }
}
