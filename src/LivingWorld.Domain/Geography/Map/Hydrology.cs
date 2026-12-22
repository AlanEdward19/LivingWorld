using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Geography.Map;

/// <summary>#637 (AD-411): a água do mapa procedural. Antes cada célula tinha 10% de chance de ser água, sorteada uma a uma: na escala de
/// 1,5 m por célula (ADR-0052) isso dava uma poça de 1,5 m a cada 15 m² (a Vila da semente 4242: 718 manchas, 700 delas de até 4 células),
/// em todo quarteirão e no meio da rua. Agora a água é a que um lugar tem: um riacho que corre pela mata da borda do mapa (fora do miolo
/// onde a vila nasce, sem cortar a rua ao meio) e nascentes raras, uma por <see cref="SpringAreaCells"/> células (~75 m × 75 m),
/// afastadas entre si. O lugar da vila (a âncora do assentamento: a praça) fica seco, a ao menos <see cref="KeepDryCells"/> da água: a vila
/// que nasce dentro da faixa (o mundo de código nasce no canto, em (5, 5)) fica na margem, com o riacho entre ela e a borda, e nenhuma
/// nascente brota perto dela. Determinística: só depende da semente e do tamanho, num stream próprio (<see cref="StreamKey"/>), sem deslocar os
/// outros sorteios do gerador (terreno, bioma, altitude e recursos ficam os mesmos).</summary>
public static class Hydrology
{
    /// <summary>O stream do RNG da água ("HYDR"), derivado da semente do mapa.</summary>
    public const long StreamKey = 0x48594452;

    /// <summary>Uma nascente por esta área (células): 2 500 células de 2,25 m² ≈ 0,56 ha, ~75 m × 75 m. Ao menos uma por mapa.</summary>
    public const int SpringAreaCells = 2500;

    /// <summary>Distância mínima entre duas nascentes (células): meio lado da área de cada uma (25 células, 37,5 m).</summary>
    public const int SpringSpacingCells = 25;

    /// <summary>Mapa com o lado menor que isto (45 m) não tem riacho: só a nascente.</summary>
    public const int BrookMinSide = 30;

    /// <summary>O riacho corre na faixa da borda até esta fração do lado (a mata em volta da vila; a vila ocupa ~70% do meio).</summary>
    public const double BrookBand = 0.12;

    /// <summary>Largura do riacho em células (3 m).</summary>
    public const int BrookWidth = 2;

    /// <summary>A âncora do assentamento fica a ao menos esta distância (células, 4,5 m) da água.</summary>
    public const int KeepDryCells = 3;

    /// <summary>As células com água do mapa <paramref name="width"/> × <paramref name="height"/> (índice y × largura + x).
    /// <paramref name="keepDry"/>: as âncoras dos assentamentos, que ficam secas (<see cref="KeepDryCells"/>).</summary>
    public static bool[] Generate(ulong seed, int width, int height, IReadOnlyList<CellCoord>? keepDry = null)
    {
        var water = new bool[Math.Max(0, width * height)];
        if (width <= 0 || height <= 0) return water;
        var rng = new WorldRng(seed).Derive(StreamKey);
        var dry = (keepDry ?? []).Select(c => (c.X, c.Y)).ToList();
        var brook = new List<(int X, int Y)>();
        if (Math.Min(width, height) >= BrookMinSide)
            Brook(rng, width, height, water, brook, dry);
        Springs(rng, width, height, water, brook, dry);
        return water;
    }

    /// <summary>O riacho: de uma borda à oposta, paralelo a um dos lados (sorteado), a uma distância da borda dentro de <see cref="BrookBand"/>,
    /// serpenteando um passo de cada vez (sem salto: o leito é contínuo). O lado cuja faixa passa perto de uma âncora é trocado pelo
    /// seguinte (norte, sul, oeste, leste) que não passe; se todos passam, fica o sorteado.</summary>
    private static void Brook(WorldRng rng, int width, int height, bool[] water, List<(int X, int Y)> cells, List<(int X, int Y)> dry)
    {
        int drawn = (int)(rng.NextDouble() * 4); // 0 norte, 1 sul, 2 oeste, 3 leste
        int side = drawn, lo = 1, hi = BandOf(drawn < 2 ? height : width) - BrookWidth;
        for (int k = 0; k < 4; k++)
            if (Room((drawn + k) % 4, width, height, dry) is { } room) { side = (drawn + k) % 4; (lo, hi) = room; break; }
        bool alongX = side < 2;
        int length = alongX ? width : height;
        int across = alongX ? height : width;
        int depth = lo + (int)(rng.NextDouble() * (hi - lo + 1));
        int drift = 0;
        for (int t = 0; t < length; t++)
        {
            for (int w = 0; w < BrookWidth; w++)
            {
                int d = side is 0 or 2 ? depth + w : across - 1 - depth - w;
                Mark(alongX ? t : d, alongX ? d : t, width, water, cells);
            }
            // a curva: a tendência muda devagar; o passo é de no máximo uma célula para o lado (o leito segue ligado na diagonal)
            double roll = rng.NextDouble();
            if (roll < 0.2) drift = -1;
            else if (roll < 0.4) drift = 1;
            else if (roll < 0.55) drift = 0;
            int next = Math.Clamp(depth + drift, lo, hi);
            if (next == depth) drift = 0;
            depth = next;
        }
    }

    private static int BandOf(int across) => Math.Max(BrookWidth + 2, (int)(across * BrookBand));

    /// <summary>As profundidades (distância da borda) em que o riacho do lado <paramref name="side"/> pode correr, longe de
    /// <see cref="KeepDryCells"/> de cada âncora: a vila que nasce na faixa fica na margem (o riacho passa entre ela e a borda, com chão
    /// além dele) ou, sem lugar ali, o riacho passa do lado de dentro; nulo se nenhum dos dois cabe na faixa.</summary>
    private static (int Lo, int Hi)? Room(int side, int width, int height, List<(int X, int Y)> dry)
    {
        int lo = 1, hi = BandOf(side < 2 ? height : width) - BrookWidth;
        foreach (var (x, y) in dry)
        {
            int fromEdge = side switch { 0 => y, 1 => height - 1 - y, 2 => x, _ => width - 1 - x };
            int outer = fromEdge - KeepDryCells - (BrookWidth - 1); // a maior profundidade com o riacho entre a âncora e a borda
            if (outer >= lo) hi = Math.Min(hi, outer);
            else lo = Math.Max(lo, fromEdge + KeepDryCells);
        }
        return lo <= hi ? (lo, hi) : null;
    }

    /// <summary>As nascentes: uma célula cada, uma por <see cref="SpringAreaCells"/> (ao menos uma), longe umas das outras (meio lado da área
    /// de cada uma), do riacho (o riacho já é água ali) e da âncora do assentamento. Posição sorteada; até 40 tentativas cada.</summary>
    private static void Springs(WorldRng rng, int width, int height, bool[] water, List<(int X, int Y)> brook, List<(int X, int Y)> dry)
    {
        int count = Math.Max(1, (int)Math.Round((double)width * height / SpringAreaCells, MidpointRounding.AwayFromZero));
        int spacing = SpringSpacingCells;
        var placed = new List<(int X, int Y)>();
        for (int n = 0; n < count; n++)
            for (int attempt = 0; attempt < 40; attempt++)
            {
                int x = (int)(rng.NextDouble() * width);
                int y = (int)(rng.NextDouble() * height);
                if (water[y * width + x] || Near(placed, x, y, spacing) || Near(brook, x, y, spacing / 2) || Near(dry, x, y, KeepDryCells)) continue;
                water[y * width + x] = true;
                placed.Add((x, y));
                break;
            }
    }

    private static bool Near(List<(int X, int Y)> cells, int x, int y, int distance)
    {
        long limit = (long)distance * distance;
        foreach (var c in cells)
        {
            long dx = c.X - x, dy = c.Y - y;
            if (dx * dx + dy * dy < limit) return true;
        }
        return false;
    }

    private static void Mark(int x, int y, int width, bool[] water, List<(int X, int Y)> cells)
    {
        if (x < 0 || y < 0 || x >= width || y * width + x >= water.Length || water[y * width + x]) return;
        water[y * width + x] = true;
        cells.Add((x, y));
    }
}
