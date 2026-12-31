using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1418: por onde um carro vai: pela rua, com curva aberta, saindo da vaga e entrando nela ao comprido. Fora da rua só se não há outro jeito, e nunca por prédio, água ou quintal.</summary>
internal static class CarRoad
{
    private const int Margin = 20, Street = 1, Paved = 4, Rough = 8; // o peso de uma célula: a rua, a calçada, o resto
    private static readonly (int X, int Y)[] Ways = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)];
    private static readonly int[] TurnCost = [0, 4, 30, 90, 200]; // por oitavo de volta: o carro não dá meia-volta no lugar

    /// <summary>As células depois de <paramref name="from"/> até <paramref name="to"/>; nulas sem caminho. Os eixos são os das vagas das pontas (nulo: qualquer rumo).</summary>
    internal static List<CellCoord>? Find(WorldState world, StreetNetwork net, CellCoord from, (int X, int Y)? leaves, CellCoord to, (int X, int Y)? enters, IReadOnlySet<CellCoord> parked)
    {
        int x0 = Math.Max(0, Math.Min(from.X, to.X) - Margin), y0 = Math.Max(0, Math.Min(from.Y, to.Y) - Margin);
        int w = Math.Min(world.Map.Width - 1, Math.Max(from.X, to.X) + Margin) - x0 + 1, h = Math.Min(world.Map.Height - 1, Math.Max(from.Y, to.Y) + Margin) - y0 + 1;
        var cost = new int[w * h * 8];
        var back = new int[w * h * 8];
        var ground = new byte[w * h]; // 0: ainda não olhada; 255: não passa
        Array.Fill(cost, int.MaxValue);
        int start = (from.Y - y0) * w + from.X - x0, goal = (to.Y - y0) * w + to.X - x0, entered = 0;
        var open = new PriorityQueue<int, long>();
        for (int d = 0; d < 8; d++)
            if (leaves is not { } axis || Ways[d].X * axis.X + Ways[d].Y * axis.Y != 0) Go(start, d, d, 0, -1);
        while (open.TryDequeue(out int at, out long rank))
        {
            int cell = at / 8, way = at % 8;
            if ((int)(rank >> 28) != cost[at] + Left(cell)) continue;
            if (cell == goal)
            {
                var path = new List<CellCoord>();
                for (int s = at; s >= 0; s = back[s]) path.Add(new CellCoord(x0 + s / 8 % w, y0 + s / 8 / w));
                path.Reverse();
                return path;
            }
            for (int turn = -2; turn <= 2; turn++) Go(cell, way, (way + turn + 8) % 8, cost[at], at);
        }
        return null;

        void Go(int cell, int was, int way, int spent, int by)
        {
            int ax = cell % w, ay = cell / w, x = ax + Ways[way].X, y = ay + Ways[way].Y;
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int next = y * w + x;
            if (next == goal && enters is { } axis && Ways[way] != axis && Ways[way] != (-axis.X, -axis.Y)) return; // para ao comprido
            int weigh = Ground(next);
            if (weigh == 255) return;
            bool aslant = way % 2 == 1;
            if (aslant && (Ground(ay * w + x) == 255 || Ground(y * w + ax) == 255)) return;
            int eighths = Math.Abs(way - was);
            int total = spent + (aslant ? 14 : 10) * weigh + TurnCost[Math.Min(eighths, 8 - eighths)], state = next * 8 + way;
            if (total >= cost[state]) return;
            cost[state] = total;
            back[state] = by;
            open.Enqueue(state, ((long)(total + Left(next)) << 28) + entered++);
        }

        int Left(int cell)
        {
            int dx = Math.Abs(cell % w - goal % w), dy = Math.Abs(cell / w - goal / w);
            return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
        }

        int Ground(int i)
        {
            if (ground[i] != 0) return ground[i];
            var cell = new CellCoord(x0 + i % w, y0 + i / w);
            bool shut = i != goal && i != start && parked.Contains(cell) || !world.Map.TryGetCell(cell, out var land) || land.HasWater && !net.Contains(cell) || !HomeFreight.Free(world, cell) || StreetRoutes.YardOwnerAt(world, cell) is not null;
            return ground[i] = shut ? (byte)255 : (byte)(net.Contains(cell) ? Street : world.Ground?.PavingAt(cell.Y * world.Map.Width + cell.X) is { } paving && paving != GroundSurface.None ? Paved : Rough);
        }
    }

    /// <summary>Por onde se deixa o mapa: cada rua que chega à borda dele, no meio da largura dela. Sem nenhuma, as duas pontas da rua principal.</summary>
    internal static List<CellCoord> Exits(StreetNetwork net, int width, int height)
    {
        var exits = new List<CellCoord>();
        Side(height, i => new CellCoord(0, i));
        Side(height, i => new CellCoord(width - 1, i));
        Side(width, i => new CellCoord(i, 0));
        Side(width, i => new CellCoord(i, height - 1));
        if (exits.Count > 0) return exits;

        CellCoord? west = null, east = null, north = null, south = null;
        for (int i = 0; i < net.Count; i++)
        {
            if (!net.IsMain[i] || net.InSquare(i)) continue;
            var c = net.Cells[i];
            if (west is not { } w || c.X < w.X) west = c;
            if (east is not { } e || c.X > e.X) east = c;
            if (north is not { } n || c.Y < n.Y) north = c;
            if (south is not { } s || c.Y > s.Y) south = c;
        }
        if (west is not { } l || east is not { } r || north is not { } t || south is not { } d) return exits;
        exits.AddRange(r.X - l.X >= d.Y - t.Y ? [l, r] : [t, d]); // para o lado em que a rua principal corre
        return exits;

        void Side(int length, Func<int, CellCoord> at)
        {
            for (int i = 0, first = -1; i <= length; i++)
            {
                bool street = i < length && net.Contains(at(i));
                if (street && first < 0) first = i;
                if (street || first < 0) continue;
                exits.Add(at((first + i - 1) / 2));
                first = -1;
            }
        }
    }
}
