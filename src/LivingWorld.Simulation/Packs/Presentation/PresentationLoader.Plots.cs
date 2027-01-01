using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#1505: o que há num terreno sem prédio: a praça, o jardim, o estacionamento. Só imagem. <see cref="Name"/>: o que a placa diz; nulo = sem placa.</summary>
public sealed record PresentationPlot(
    string Kind, int X, int Y, int Width, int Depth, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null);

public static partial class PresentationLoader
{
    public const int MaxPlots = 900, MaxPlotSide = 120;
    public static readonly IReadOnlyList<string> PlotKinds = ["plaza", "garden", "parking", "court", "playground", "allotment", "yard", "works", "sundial"];

    private static PresentationPlot Plot(JsonObject o, string at)
    {
        Only(o, at, "kind", "x", "y", "width", "depth", "name");
        string? name = o["name"] is null ? null : Line(o["name"], $"{at}.name");
        return new(OneOf(o, "kind", at, PlotKinds, null), Whole(o, "x", at, 0, 100_000, 0), Whole(o, "y", at, 0, 100_000, 0), Whole(o, "width", at, 3, MaxPlotSide, 8), Whole(o, "depth", at, 3, MaxPlotSide, 8), name);
    }
}
