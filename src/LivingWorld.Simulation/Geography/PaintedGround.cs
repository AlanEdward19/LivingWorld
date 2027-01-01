using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Geography;

/// <summary>#1367: o chão autorado sem escrever célula por célula: <c>Cells: {Terrain, Biome, Altitude?, Patches: [{X, Y, Width, Depth, Round?, Terrain?, Biome?, Altitude?, Water?}]}</c>. O mapa inteiro
/// nasce com o chão de base, e cada mancha (retângulo, ou a elipse dentro dele com <c>Round</c>) pinta por cima, na ordem: o parque, o lago, a orla.</summary>
internal static class PaintedGround
{
    private const int MaxPatches = 256;

    internal static Result<List<MapCell>> Paint(JsonObject ground, int width, int height)
    {
        static Result<List<MapCell>> Bad(string why) => Result<List<MapCell>>.Fail(why);
        if (width is < 1 or > 1024 || height is < 1 or > 1024) return Bad("Cells: com o chão pintado o mapa vai de 1 a 1024 por lado");
        if (!Whole(ground["Terrain"], out int terrain) || !Whole(ground["Biome"], out int biome)) return Bad("Cells: {Terrain, Biome, Altitude?, Patches?}");
        int altitude = 0;
        if (ground["Altitude"] is { } a && !Whole(a, out altitude)) return Bad("Cells.Altitude: inteiro");
        var painted = new (int Terrain, int Biome, int Altitude, bool Water)[width * height];
        Array.Fill(painted, (terrain, biome, altitude, false));
        if (ground["Patches"] is { } node)
        {
            if (node is not JsonArray patches) return Bad("Cells.Patches: precisa ser uma lista");
            if (patches.Count > MaxPatches) return Bad($"Cells.Patches: no máximo {MaxPatches} manchas");
            for (int i = 0; i < patches.Count; i++)
            {
                string at = $"Cells.Patches[{i}]";
                if (patches[i] is not JsonObject p || !Whole(p["X"], out int x) || !Whole(p["Y"], out int y) || !Whole(p["Width"], out int w) || !Whole(p["Depth"], out int d)) return Bad($"{at}: {{X, Y, Width, Depth}}");
                if (w < 1 || d < 1 || x < 0 || y < 0 || w > width - x || d > height - y) return Bad($"{at}: sai do mapa");
                int t = terrain, b = biome, alt = altitude;
                bool water = false, round = false;
                if (p["Terrain"] is { } tn && !Whole(tn, out t) || p["Biome"] is { } bn && !Whole(bn, out b) || p["Altitude"] is { } an && !Whole(an, out alt)) return Bad($"{at}: Terrain, Biome e Altitude inteiros");
                if (p["Water"] is { } wn && !Flag(wn, out water) || p["Round"] is { } rn && !Flag(rn, out round)) return Bad($"{at}: Water e Round são true ou false");
                for (int dy = 0; dy < d; dy++)
                    for (int dx = 0; dx < w; dx++)
                    {
                        long ex = (2L * dx + 1 - w) * d, ey = (2L * dy + 1 - d) * w, r = (long)w * d; // elipse em inteiros
                        if (!round || ex * ex + ey * ey <= r * r) painted[(y + dy) * width + x + dx] = (t, b, alt, water);
                    }
            }
        }

        var cells = new List<MapCell>(painted.Length);
        for (int i = 0; i < painted.Length; i++)
            cells.Add(MapCell.WithDerivedTemperature(new CellCoord(i % width, i / width), new TerrainType(painted[i].Terrain), new BiomeType(painted[i].Biome), painted[i].Altitude, painted[i].Water, []));
        return Result<List<MapCell>>.Ok(cells);
    }

    private static bool Whole(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }

    private static bool Flag(JsonNode node, out bool value)
    {
        value = false;
        return node is JsonValue v && v.TryGetValue(out value);
    }
}
