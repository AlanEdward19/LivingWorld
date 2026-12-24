using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Mining;

/// <summary>#308: a casa da mina fica junto do veio, não onde o cenário chutou: o cenário não sabe onde a geologia pôs o minério.</summary>
internal static class MineSite
{
    /// <summary>Células livres entre a boca e a casa (o entulho e a passagem), e até onde se procura chão bom.</summary>
    private const int MouthGap = 3, SearchRing = 60;

    /// <summary>A origem da planta mais perto do melhor sinal de veio ao alcance de <paramref name="near"/>, em chão seco, de declive em
    /// que se constrói e sem prédio. Nulo = receita que não cava, mapa sem subsolo, sem veio ou sem chão: vale o lugar pedido.</summary>
    internal static CellCoord? Near(WorldState world, ProductionRecipe? recipe, CellCoord near, IReadOnlyList<CellCoord> footprint)
    {
        if (recipe is null || footprint.Count == 0 || !MineWorks.Digs(world, recipe)) return null;
        if (MineWorks.Prospect(world, world.Mines, near, recipe, recipe.Mine!) is not { } mouth) return null;
        // o centro da planta é que fica perto da boca: a origem é o canto dela
        int midX = (footprint.Min(c => c.X) + footprint.Max(c => c.X)) / 2, midY = (footprint.Min(c => c.Y) + footprint.Max(c => c.Y)) / 2;
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        for (int ring = 0; ring <= SearchRing; ring++)
        {
            if ((long)ring * ring > bestDistance) break; // nenhum anel mais largo chega mais perto
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx += Math.Abs(dy) == ring ? 1 : Math.Max(1, 2 * ring))
                {
                    long distance = (long)dx * dx + (long)dy * dy;
                    if (distance >= bestDistance) continue;
                    var origin = new CellCoord(mouth.X + dx - midX, mouth.Y + dy - midY);
                    if (!Fits(world, origin, footprint, mouth)) continue;
                    best = origin;
                    bestDistance = distance;
                }
        }
        return best;
    }

    private static bool Fits(WorldState world, CellCoord origin, IReadOnlyList<CellCoord> footprint, CellCoord mouth)
    {
        foreach (var part in footprint)
        {
            var cell = new CellCoord(origin.X + part.X, origin.Y + part.Y);
            if (Math.Abs(cell.X - mouth.X) < MouthGap && Math.Abs(cell.Y - mouth.Y) < MouthGap) return false;
            if (!world.Map.TryGetCell(cell, out var ground) || !world.Map.IsBuildable(ground) || WorkStands.IsUnderBuilding(world, cell)) return false;
        }
        return true;
    }
}
