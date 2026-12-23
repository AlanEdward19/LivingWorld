using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#825: o lugar que o dado diz pela cidade, e não por uma célula: o mesmo cenário serve a qualquer mapa e seed.</summary>
internal static class PowerPlaces
{
    /// <summary>A célula a <paramref name="cells"/> células do centro da primeira cidade (a mais perto dessa distância, se o mapa ou o chão não dão). O
    /// rumo sai do nome <paramref name="id"/>, então dois lugares à mesma distância não caem juntos. Depende só do que não muda no mundo, a não ser com
    /// <paramref name="ground"/>, que pede chão aberto onde alguém pode pisar. Nulo sem cidade ou sem célula que sirva.</summary>
    internal static CellCoord? Near(WorldState world, int cells, string id, bool ground)
    {
        if (world.Cities.Count == 0) return null;
        var center = world.Cities.MinBy(c => c.Id.Value)!.Location;
        ulong turn = id.Aggregate(0UL, (hash, c) => StableHash.Mix(unchecked((long)(hash + c))));
        for (int off = 0; off <= PowerFormTokens.MaxNearCells; off++)
        {
            if (cells - off >= 0 && OnRing(world, center, cells - off, turn, ground) is { } inner) return inner;
            if (off > 0 && OnRing(world, center, cells + off, turn, ground) is { } outer) return outer;
        }
        return null;
    }

    private static CellCoord? OnRing(WorldState world, CellCoord center, int far, ulong turn, bool ground)
    {
        var ring = new List<CellCoord>();
        for (int y = Math.Max(0, center.Y - far); y <= Math.Min(world.Map.Height - 1, center.Y + far); y++)
            for (int x = Math.Max(0, center.X - far); x <= Math.Min(world.Map.Width - 1, center.X + far); x++)
            {
                double dx = x - center.X, dy = y - center.Y;
                if ((int)Math.Round(Math.Sqrt(dx * dx + dy * dy)) != far) continue;
                var cell = new CellCoord(x, y);
                if (world.Map.TryGetCell(cell, out _) && (!ground || PowerMobility.ObstacleM(world, cell) <= 0 && PlayerGround.Walkable(world, cell))) ring.Add(cell);
            }
        return ring.Count == 0 ? null : ring[(int)(turn % (ulong)ring.Count)];
    }
}
