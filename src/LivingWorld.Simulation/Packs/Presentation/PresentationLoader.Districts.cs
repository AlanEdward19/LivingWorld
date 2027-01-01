using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#1504: a cara de um bairro, em <c>Presentation.districts</c>: um retângulo do mapa, as cores de parede que os prédios dele sorteiam pelo id, a cor do vidro, a fuligem (0 a 1) e se há
/// gárgulas nos cantos do alto. Só desenho: planta, altura e material continuam os do motor. Onde dois se cruzam, vale o primeiro da lista.</summary>
public sealed record PresentationDistrict(string Id, int X, int Y, int Width, int Depth, IReadOnlyList<string> Walls,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Glass = null, double Grime = 0, bool Gargoyles = false);

public static partial class PresentationLoader
{
    public const int MaxDistricts = 60, MaxDistrictWalls = 16;

    private static PresentationDistrict District(JsonObject o, string at)
    {
        Only(o, at, "id", "x", "y", "width", "depth", "walls", "glass", "grime", "gargoyles");
        if (o["walls"] is not JsonArray { Count: >= 1 and <= MaxDistrictWalls } walls) throw new Invalid($"{at}.walls: de 1 a {MaxDistrictWalls} cores");
        bool gargoyles = o["gargoyles"] is { } stone && (stone is JsonValue value && value.TryGetValue(out bool has) ? has : throw new Invalid($"{at}.gargoyles: use true ou false"));
        return new(Id(o, at, "id"), Whole(o, "x", at, 0, 100_000, 0), Whole(o, "y", at, 0, 100_000, 0), Whole(o, "width", at, 1, 4000, 40), Whole(o, "depth", at, 1, 4000, 40),
            walls.Select((c, i) => ColorOf(c, $"{at}.walls[{i}]")).ToList(), o["glass"] is null ? null : ColorOf(o["glass"], $"{at}.glass"), Number(o, "grime", at, 0, 1, 0), gargoyles);
    }
}
