using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Geography;

/// <summary>#1369: a estrada com curva: em vez de um retângulo, <c>Path</c> é a linha do meio da pista (pontos <c>[x, y]</c> em células, com fração) e <c>Width</c> a largura.
/// Valem todas as células cujo centro fica a meia largura da linha, uma vez cada, de cima para baixo e da esquerda para a direita.</summary>
public static class RoadPath
{
    public const int MaxPoints = 400, MaxWidth = 24;

    /// <summary>Os pontos da linha; nulo se algum não serve.</summary>
    public static IReadOnlyList<(double X, double Y)>? PointsOf(JsonNode node, int width, int height)
    {
        if (node is not JsonArray { Count: >= 2 and <= MaxPoints } list) return null;
        var points = new List<(double X, double Y)>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonArray { Count: 2 } pair || pair[0] is not JsonValue a || pair[1] is not JsonValue b
                || !a.TryGetValue(out double x) || !b.TryGetValue(out double y) || !(x >= 0 && x <= width && y >= 0 && y <= height)) return null;
            points.Add((x, y));
        }
        return points;
    }

    public static IReadOnlyList<CellCoord>? CellsOf(JsonNode node, int wide, int width, int height)
    {
        if (wide is < 1 or > MaxWidth || PointsOf(node, width, height) is not { } points) return null;
        double half = wide / 2.0;
        var found = new HashSet<CellCoord>();
        for (int i = 1; i < points.Count; i++)
        {
            var (ax, ay) = points[i - 1];
            var (bx, by) = points[i];
            double dx = bx - ax, dy = by - ay, square = dx * dx + dy * dy;
            int left = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - half)), right = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(ax, bx) + half));
            int top = Math.Max(0, (int)Math.Floor(Math.Min(ay, by) - half)), bottom = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(ay, by) + half));
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    double px = x + 0.5 - ax, py = y + 0.5 - ay;
                    double t = square > 0 ? Math.Clamp((px * dx + py * dy) / square, 0, 1) : 0;
                    double ox = px - dx * t, oy = py - dy * t;
                    if (ox * ox + oy * oy <= half * half) found.Add(new CellCoord(x, y));
                }
        }
        return found.OrderBy(c => c.Y).ThenBy(c => c.X).ToList();
    }
}
