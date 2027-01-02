using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#1369: a arrumação de sala: a peça principal no meio da parede do fundo (<see cref="ObjectPlaces.Head"/>) e as outras em fileiras voltadas para ela, com um corredor no meio e
/// um entre as fileiras. Só dá a ordem dos lugares a tentar; quem aceita é a regra de sempre (<see cref="FurniturePlacement"/> e o caminho até a porta). Função pura.</summary>
public static partial class FurniturePlanner
{
    private static readonly int[] Turns = [0, 90, 180, 270];

    private static IEnumerable<FurnitureBody> Arranged(string place, IReadOnlySet<CellCoord> room, int w, int d, IReadOnlySet<WallEdge> walls, CellCoord from, List<FurnitureBody> heads, IReadOnlySet<CellCoord> taken)
    {
        if (room.Count == 0) yield break;
        int minX = room.Min(c => c.X), maxX = room.Max(c => c.X), minY = room.Min(c => c.Y), maxY = room.Max(c => c.Y);
        if (place == ObjectPlaces.Head)
        {
            var order = Turns
                .SelectMany(facing => room.Select(cell => new FurnitureBody(cell, w, d, facing)))
                .Where(body => FurniturePlacement.BackOnWall(body, walls))
                .OrderByDescending(body => Deep(body.Facing, from)) // a parede mais longe da entrada
                .ThenBy(body => Math.Abs(Off(body)))
                .ThenBy(body => body.Origin.Y).ThenBy(body => body.Origin.X).ThenBy(body => body.Facing);
            foreach (var body in order)
            {
                heads.Add(body); // a última tentada é a que ficou
                yield return body;
            }

            yield break;
        }

        if (place == ObjectPlaces.Spread)
        {
            // #1505: uma malha com corredor em volta de cada peça; primeiro o lugar mais longe do que já está na sala
            int look = Turns.OrderBy(f => Deep(f, from)).ThenBy(f => f).Last();
            var near = taken.Where(room.Contains).ToList();
            int away(CellCoord c) => near.Count == 0 ? 0 : near.Min(t => Math.Abs(t.X - c.X) + Math.Abs(t.Y - c.Y));
            var (stepX, stepY) = look is 0 or 180 ? (w + 2, d + 2) : (d + 2, w + 2);
            foreach (var body in room
                .Select(cell => new FurnitureBody(cell, w, d, look))
                .Where(b => b.Cells.All(room.Contains))
                .Where(b => (b.Cells.Min(c => c.X) - minX - 1) % stepX == 0 && (b.Cells.Min(c => c.Y) - minY - 1) % stepY == 0)
                .OrderByDescending(b => b.Cells.Min(away)).ThenBy(b => b.Origin.Y).ThenBy(b => b.Origin.X))
                yield return body;
            yield break;
        }

        int front = heads.FindLastIndex(h => room.Contains(h.Origin)) is >= 0 and var known ? heads[known].Facing : Turns.OrderByDescending(f => Deep(f, from)).First();
        int turn = place == ObjectPlaces.RowsBack ? front : (front + 180) % 360;
        var (bx, by) = ObjectFootprint.Back(front);
        int wall = by != 0 ? by < 0 ? minY : maxY : bx < 0 ? minX : maxX;
        int low = by != 0 ? minX : minY, high = by != 0 ? maxX : maxY, aisle = (low + high) / 2;
        int skip = heads.Count > 0 ? 2 : 1;
        var rows = new List<(int Row, int Side, FurnitureBody Body)>();
        foreach (var cell in room)
        {
            var body = new FurnitureBody(cell, w, d, turn);
            int near = int.MaxValue, least = int.MaxValue, most = int.MinValue;
            foreach (var c in body.Cells)
            {
                near = Math.Min(near, Math.Abs((by != 0 ? c.Y : c.X) - wall));
                int side = by != 0 ? c.X : c.Y;
                least = Math.Min(least, side);
                most = Math.Max(most, side);
            }

            if (near < skip || (near - skip) % (d + 1) != 0 || least <= aisle && most >= aisle) continue;
            int away = least > aisle ? least - aisle - 1 : aisle - 1 - most;
            if (away % w != 0) continue;
            rows.Add((near, away, body));
        }

        foreach (var (_, _, body) in rows.OrderBy(r => r.Row).ThenBy(r => r.Side).ThenBy(r => r.Body.Origin.Y).ThenBy(r => r.Body.Origin.X)) yield return body;

        // quão fundo fica a parede desse lado, vista da entrada
        int Deep(int facing, CellCoord entry)
        {
            var (x, y) = ObjectFootprint.Back(facing);
            return x < 0 ? entry.X - minX : x > 0 ? maxX - entry.X : y < 0 ? entry.Y - minY : maxY - entry.Y;
        }

        // distância do meio da parede (em meias células)
        int Off(FurnitureBody body)
        {
            var end = body.At(body.Width - 1, 0);
            return body.Facing is 0 or 180 ? body.Origin.X + end.X - minX - maxX : body.Origin.Y + end.Y - minY - maxY;
        }
    }
}
