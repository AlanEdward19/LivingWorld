using System.Text;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;

namespace LivingWorld.Api.Visual.Layers;

/// <summary>#1369: o chão do mundo em linhas de letras repetidas (<c>40a3c</c>), para quem o pede com <c>map=rows</c>. Célula a célula, com chave e valor, o mapa de duas
/// cidades são 48 MB de texto; assim são poucos KB. Sem o pedido, as camadas saem como sempre.</summary>
public static class MapRows
{
    public const string Asked = "rows";
    private const int Letters = 26;

    /// <summary>As mesmas camadas, com terreno, bioma e água em <c>rows</c>: a letra é <c>'a' + id</c>, e na água <c>b</c> é molhado. Um id além do alfabeto deixa a
    /// camada como era. A camada de ruas sai vazia: as mesmas ruas vão em <c>livingState.roads</c>.</summary>
    public static IReadOnlyDictionary<VisualLayerId, LayerBuildResult> Of(WorldMap map, IReadOnlyDictionary<VisualLayerId, LayerBuildResult> layers)
    {
        var drawn = layers.ToDictionary(l => l.Key, l => l.Value);
        Draw(VisualLayerId.Terrain, c => c.Terrain.Id);
        Draw(VisualLayerId.Biome, c => c.Biome.Id);
        Draw(VisualLayerId.Rivers, c => c.HasWater ? 1 : 0);
        if (drawn.ContainsKey(VisualLayerId.Roads)) drawn[VisualLayerId.Roads] = LayerBuildResult.Available(Array.Empty<object>()); // as mesmas ruas já vão no estado vivo do retrato
        return drawn;

        void Draw(VisualLayerId layer, Func<MapCell, int> id)
        {
            if (drawn.TryGetValue(layer, out var was) && was.IsModeled && Rows(map, id) is { } rows) drawn[layer] = new LayerBuildResult(true, Array.Empty<object>()) { Rows = rows };
        }
    }

    private static string[]? Rows(WorldMap map, Func<MapCell, int> id)
    {
        var letters = new char[map.Width * map.Height];
        foreach (var cell in map.Cells)
        {
            if (id(cell) is not (>= 0 and < Letters and var kind)) return null;
            letters[cell.Coord.Y * map.Width + cell.Coord.X] = (char)('a' + kind);
        }

        return Lines(letters, map.Width);
    }

    /// <summary>Cada linha de <paramref name="width"/> letras com as repetidas contadas: <c>aaab</c> é <c>3ab</c>.</summary>
    public static string[] Lines(char[] letters, int width)
    {
        var rows = new string[letters.Length / width];
        var row = new StringBuilder();
        for (int y = 0; y < rows.Length; y++)
        {
            row.Clear();
            int start = y * width, end = start + width;
            for (int from = start, x = start + 1; x <= end; x++)
            {
                if (x < end && letters[x] == letters[from]) continue;
                if (x - from > 1) row.Append(x - from);
                row.Append(letters[from]);
                from = x;
            }

            rows[y] = row.ToString();
        }

        return rows;
    }
}
