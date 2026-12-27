using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Cities;

/// <summary>#308: o chão que a serra toma de quem anda e de quem constrói: o poço e o monte de rejeito de cada mina, a boca de cada gruta e as
/// células que são lugar de dormir dela. Mundo sem relevo não tem nenhum.</summary>
internal static class HillGround
{
    /// <summary>A célula não serve de destino de passeio, de coleta nem de campo.</summary>
    internal static bool Takes(WorldState world, CellCoord cell)
    {
        if (world.Map.Geology is not { HasSubsoil: true } g) return false;
        if (world.Mines?.Keeps(cell) == true || g.BedAt(cell) is not null) return true;
        foreach (var cave in g.Caves) if (cave.Mouth == cell) return true;
        return false;
    }

    internal static void AddTo(WorldState world, HashSet<CellCoord> cells)
    {
        if (world.Map.Geology is not { HasSubsoil: true } g) return;
        if (world.Mines is { } mines) cells.UnionWith(mines.Kept);
        foreach (var cave in g.Caves)
        {
            cells.Add(cave.Mouth);
            cells.UnionWith(cave.Beds);
        }
    }

    /// <summary>Onde não nasce árvore: a boca da gruta com a passagem em frente, e a mina.</summary>
    internal static void AddClearings(WorldState world, List<PlayerNature.ClearZone> zones)
    {
        if (world.Map.Geology is not { HasSubsoil: true } g) return;
        foreach (var cave in g.Caves)
        {
            int x = Math.Min(cave.Mouth.X, cave.Front.X), y = Math.Min(cave.Mouth.Y, cave.Front.Y);
            zones.Add(new PlayerNature.ClearZone(x - 1, y - 1, Math.Abs(cave.Mouth.X - cave.Front.X) + 3, Math.Abs(cave.Mouth.Y - cave.Front.Y) + 3));
        }
        if (world.Mines is not { } ledger) return;
        foreach (var mine in ledger.Mines)
            foreach (var cut in mine.Cuts)
            {
                if (!cut.Shaft) continue;
                zones.Add(new PlayerNature.ClearZone(cut.X - 2, cut.Y - 2, 5, 5));
                if (cut.SpoilCells > 0) zones.Add(new PlayerNature.ClearZone(cut.SpoilX - cut.SpoilCells, cut.SpoilY - cut.SpoilCells, 2 * cut.SpoilCells + 1, 2 * cut.SpoilCells + 1));
            }
    }
}
