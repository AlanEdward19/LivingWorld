using System.Text.Json.Nodes;
using LivingWorld.Simulation.Geography;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#1369: <c>Presentation.highways</c>: a rodovia e as placas dela. Só imagem: a rua que o motor conhece é a de <c>Settlements[].Streets</c>.</summary>
public static partial class PresentationLoader
{
    public const int MaxHighways = 40, MaxSigns = 120, MaxSignLines = 4;
    public static readonly IReadOnlyList<string> RoadStyles = ["highway", "boulevard", "runway", "taxiway", "track"];
    public static readonly IReadOnlyList<string> SignKinds = ["guide", "gantry", "service", "warning", "speed", "welcome", "billboard"];

    private static PresentationHighway Highway(JsonObject o, string at)
    {
        Only(o, at, "name", "style", "width", "from", "to", "speed", "path", "signs");
        if (o["path"] is not { } node || RoadPath.PointsOf(node, 100_000, 100_000) is not { } points) throw new Invalid($"{at}.path: lista de 2 a {RoadPath.MaxPoints} pontos [x, y]");
        double width = Number(o, "width", at, 3, RoadPath.MaxWidth, 10);
        return new PresentationHighway(o["name"] is null ? "" : Line(o["name"], $"{at}.name"), OneOf(o, "style", at, RoadStyles, "highway"), width,
            Number(o, "from", at, 3, RoadPath.MaxWidth, width), Number(o, "to", at, 3, RoadPath.MaxWidth, width), Whole(o, "speed", at, 10, 200, 80),
            points.Select(p => (IReadOnlyList<double>)[p.X, p.Y]).ToList(), List(o["signs"], $"{at}.signs", MaxSigns, Sign));
    }

    private static PresentationSign Sign(JsonObject o, string at)
    {
        Only(o, at, "at", "toward", "kind", "text", "arrow");
        var lines = o["text"] switch
        {
            null => [],
            JsonArray { Count: <= MaxSignLines } list => list.Select((line, i) => Line(line, $"{at}.text[{i}]")).ToList(),
            _ => throw new Invalid($"{at}.text: lista de até {MaxSignLines} linhas"),
        };
        return new PresentationSign(Number(o, "at", at, 0, 100_000, 0), OneOf(o, "toward", at, ["end", "start"], "end"), OneOf(o, "kind", at, SignKinds, null), lines,
            OneOf(o, "arrow", at, ["none", "ahead", "left", "right", "curve-left", "curve-right"], "none"));
    }

    private static string Line(JsonNode? node, string at) => Text(node) is { Length: > 0 and <= 40 } text ? text : throw new Invalid($"{at}: texto de 1 a 40 letras");
}
