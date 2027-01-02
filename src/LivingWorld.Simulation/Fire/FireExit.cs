using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o caminho de quem corre do fogo ou para ele: de dentro de casa, cômodo a cômodo até a porta e a soleira, e só então pela rua.
/// Ninguém atravessa parede. A mesma rota dá o tempo da corrida, a pose no motor e o desenho no cliente.</summary>
internal static class FireExit
{
    /// <summary>A rota de quem está numa cena de incêndio, ou corre do vendaval por cima de uma cerca (nulo para todos os outros: a rota de sempre).</summary>
    public static IReadOnlyList<CellCoord>? RouteOf(WorldState world, Npc npc, CellCoord to) => Fires.Holds(npc) || Emergencies.Scenes.Holds(npc) || Railways.RailTrips.Holds(npc) ? Objects.CarWalk.Round(world, Path(world, npc, npc.TravelOrigin, to)) // #1417
        : npc.TravelLegTo == to && npc.TravelLegEndMs - npc.ActionStartedAtMs <= WorldMillis.PerHour && Escape.FromTheGale(world, npc, npc.TravelOrigin, to) is { } run ? Objects.CarWalk.Round(world, run.Cells) : null;

    internal static IReadOnlyList<CellCoord> Path(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        var stamp = (StreetRoutes.Stamp(world), Building.LayoutVersion, world.Mines?.Shafts ?? 0); // #308: o poço novo muda por onde se passa
        var cache = world.PosePaths;
        if (cache.ExitStamp != stamp || cache.Exits.Count > 4096)
        {
            cache.Exits.Clear();
            cache.Passable = [];
            cache.ExitStamp = stamp;
        }

        // a parede, a porta e o móvel de dentro mudam só a obra daquele prédio (HomeEdit.Version), não a rua: a rota guardada vale para a obra em que foi achada
        var house = BuildingGroundIndex.Covering(world, from) ?? BuildingGroundIndex.Covering(world, to);
        var works = (house?.Edit?.Version ?? -1, house?.FamilyBeds ?? 0);
        if (!cache.Exits.TryGetValue((from, to), out var known) || known.Works != works) cache.Exits[(from, to)] = known = (works, Find(world, npc, from, to));
        return known.Path;
    }

    private static IReadOnlyList<CellCoord> Find(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        var goal = BuildingGroundIndex.Covering(world, to);
        if (BuildingGroundIndex.Covering(world, from) is not { } inside) // de fora para dentro (quem busca alguém): a saída de lá, ao contrário
            return goal is null || PlayerGround.DoorOf(goal) is null ? Outdoors(world, from, to) : [.. Find(world, npc, to, from).Reverse()];
        if (PlayerGround.DoorOf(inside) is not { } door) return Outdoors(world, from, to);
        if (goal == inside) return Within(world, npc, inside, from, to, door.Door);
        var path = new List<CellCoord> { from };
        if (Indoors(world, npc, inside, from, door.Doorstep) is { } indoors) path.AddRange(indoors);
        else if (Forced(world, inside, from, door.Doorstep) is { } way) // #1018: cômodo sem passagem até a porta: pela janela ou arrombando a parede mais fina
        {
            int street = way.Cells.FindIndex(c => BuildingGroundIndex.Covering(world, c)?.Id != inside.Id);
            path.AddRange(way.Cells.Take(street + 1));
            if (path[^1] != to) path.AddRange(Outdoors(world, path[^1], to).Skip(1));
            return path;
        }
        if (door.Doorstep != to) path.AddRange(Outdoors(world, door.Doorstep, to).Skip(1));
        return path;
    }

    /// <summary>De um cômodo a outro da mesma casa, pelas portas de dentro; se a chegada só se alcança por ela, pelo caminho que cada um tem até a porta da rua.</summary>
    private static IReadOnlyList<CellCoord> Within(WorldState world, Npc npc, Building inside, CellCoord from, CellCoord to, CellCoord door)
    {
        if (from == to) return [from];
        if (Indoors(world, npc, inside, from, to) is { } straight) return [from, .. straight];
        if (Indoors(world, npc, inside, to, from) is { } back) return [.. back.AsEnumerable().Reverse(), to];
        if (Indoors(world, npc, inside, from, door) is { } mine && Indoors(world, npc, inside, to, door) is { } theirs) return [from, .. mine, .. theirs.AsEnumerable().Reverse().Skip(1), to];
        return Forced(world, inside, from, to) is { } way ? [from, .. way.Cells] : [from]; // #1018: não há passagem: abre-se uma, nunca em linha reta pela parede
    }

    /// <summary>Pelos cômodos, contornando os móveis; se eles fecham a passagem, por cima deles (<see cref="Over"/>). Não pergunta quem pula cerca: dentro de casa não há nenhuma, e a
    /// pergunta leva à pose de quem corre, que é esta mesma rota.</summary>
    private static List<CellCoord>? Indoors(WorldState world, Npc npc, Building inside, CellCoord from, CellCoord to)
    {
        var spots = new Dictionary<CellCoord, PlayerGround.Spot?>();
        PlayerGround.Spot? At(CellCoord cell) => spots.TryGetValue(cell, out var spot) ? spot : spots[cell] = PlayerGround.At(world, cell);
        var pieces = Pieces(world, inside, from, to);
        return (pieces is null ? null : PlayerWalk.Route(world, npc, 0, from, to, At, pieces, hops: false)) ?? PlayerWalk.Route(world, npc, 0, from, to, At, blocked: null, hops: false);
    }

    /// <summary>As células do térreo com móvel, do mundo, sem a peça em que a pessoa está nem a em que ela chega (a cama de quem dorme); nulo se não há.</summary>
    private static HashSet<CellCoord>? Pieces(WorldState world, Building inside, CellCoord from, CellCoord to)
    {
        if (world.ObjectCatalog is not { } catalog || inside.Position is not { } origin) return null;
        HashSet<CellCoord>? taken = null;
        foreach (var piece in HomeFurniture.Of(inside, catalog))
        {
            if (piece.Spot is not { Floor: 0 } spot) continue;
            var cells = FurnitureBody.Of(catalog.Find(piece.Id), spot.Cell, spot.Facing).Cells.Select(c => new CellCoord(origin.X + c.X, origin.Y + c.Y)).ToList();
            if (!cells.Contains(from) && !cells.Contains(to)) (taken ??= []).UnionWith(cells);
        }

        return taken;
    }

    /// <summary>#1018: como se passa onde não há passagem: <see cref="Over"/> (os móveis a fecham), <see cref="Window"/> (só a parede da rua no caminho) ou <see cref="Breach"/>
    /// (uma parede de dentro).</summary>
    internal const string Over = "over", Window = "window", Breach = "breach";

    /// <summary>O peso, em passos, de sair pela janela e de arrombar uma parede de dentro: a porta mais longe da casa ainda vence as duas, e a janela vence o arrombo.</summary>
    private const int WindowSteps = 1_000, BreachSteps = 100_000;

    /// <summary>#1018: o caminho de quem está num cômodo sem passagem, célula a célula pelos quatro lados (depois de <paramref name="from"/>), e como ele passa. Só pelas células do
    /// prédio e pela volta dele. Nulo se a planta não liga as duas pontas.</summary>
    internal static (List<CellCoord> Cells, string? How)? Forced(WorldState world, Building building, CellCoord from, CellCoord to)
    {
        var spots = new Dictionary<CellCoord, PlayerGround.Spot?>();
        PlayerGround.Spot? At(CellCoord cell) => spots.TryGetValue(cell, out var known) ? known : spots[cell] = PlayerGround.At(world, cell) is { } spot && spot.Building.Id == building.Id ? spot : null;
        var cost = new Dictionary<CellCoord, int> { [from] = 0 };
        var before = new Dictionary<CellCoord, CellCoord>();
        var open = new PriorityQueue<CellCoord, (int, int)>();
        int order = 0;
        open.Enqueue(from, (0, order));
        var done = new HashSet<CellCoord>();
        while (open.TryDequeue(out var cell, out _))
        {
            if (!done.Add(cell)) continue;
            if (cell == to) break;
            var here = At(cell);
            foreach (var (dx, dy) in new[] { (0, -1), (-1, 0), (1, 0), (0, 1) })
            {
                var next = new CellCoord(cell.X + dx, cell.Y + dy);
                var there = At(next);
                if (done.Contains(next) || there is null && (here is null && !Skirts(next) || next != to && !Free(world, next.X, next.Y))) continue;
                bool wall = (here ?? there) is { } side && side.Closed(cell, next);
                int total = cost[cell] + 1 + (!wall ? 0 : here is null || there is null ? WindowSteps : BreachSteps);
                if (cost.TryGetValue(next, out int known) && known <= total) continue;
                (cost[next], before[next]) = (total, cell);
                open.Enqueue(next, (total, ++order));
            }
        }

        if (!done.Contains(to)) return null;
        var path = new List<CellCoord>();
        for (var at = to; at != from; at = before[at]) path.Add(at);
        path.Reverse();
        return (path, cost[to] >= BreachSteps ? Breach : cost[to] >= WindowSteps ? Window : null);

        bool Skirts(CellCoord cell) // encostada no prédio, também na quina
        {
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                    if (At(new CellCoord(cell.X + x, cell.Y + y)) is not null) return true;
            return false;
        }
    }

    /// <summary>#1018: como sai quem corre agora do prédio em chamas, quando não é pela porta; nulo para todos os outros.</summary>
    internal static string? HowOf(WorldState world, Npc npc)
    {
        if (npc.CurrentAction != Domain.Behavior.ActionType.Travel || npc.TravelLegTo is not { } to || BuildingGroundIndex.Covering(world, npc.TravelOrigin) is not { } inside) return null;
        string? how = null;
        var path = Path(world, npc, npc.TravelOrigin, to);
        var pieces = Pieces(world, inside, npc.TravelOrigin, to);
        for (int i = 1; i < path.Count; i++)
        {
            if (pieces?.Contains(path[i]) == true) how ??= Over;
            if (PlayerGround.At(world, path[i - 1]) is not { } here || here.Building.Id != inside.Id) break;
            if (!Crosses(here, path[i - 1], path[i])) continue;
            if (BuildingGroundIndex.Covering(world, path[i]) is not null) return Breach;
            how = Window;
        }

        return how;
    }

    /// <summary>Quantas paredes de dentro de um prédio este caminho arromba.</summary>
    internal static int Breaks(WorldState world, IReadOnlyList<CellCoord> path)
    {
        int walls = 0;
        for (int i = 1; i < path.Count; i++)
            if (BuildingGroundIndex.Covering(world, path[i - 1]) is { } a && BuildingGroundIndex.Covering(world, path[i])?.Id == a.Id
                && PlayerGround.At(world, path[i - 1]) is { } here && Crosses(here, path[i - 1], path[i])) walls++;
        return walls;
    }

    private static bool Crosses(PlayerGround.Spot here, CellCoord a, CellCoord b) => Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) == 1 && here.Closed(a, b);

    /// <summary>Quanto o contorno pode se afastar do retângulo entre a saída e a chegada, em células.</summary>
    private const int Margin = 48;
    private const int RunCells = 384, EndCells = 96; // #1369: até onde se procura a corrida inteira de uma vez; além disso, só o começo e o fim dela

    /// <summary>Pela rua: a rota de sempre; se ela passa por cima de algum prédio (casa colada, ou o outro lado da própria casa), o contorno.</summary>
    private static IReadOnlyList<CellCoord> Outdoors(WorldState world, CellCoord from, CellCoord to)
    {
        var usual = StreetRoutes.PathOf(world, from, to);
        for (int i = 1; i < usual.Count; i++)
            if (!Free(world, usual[i].X, usual[i].Y) && BuildingGroundIndex.Covering(world, usual[i]) is not null)
                return Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y)) > RunCells ? Patched(world, usual) : Around(world, from, to) ?? usual;
        return OverFences(world, from, to, usual) ?? usual;
    }

    /// <summary>#1369: numa rota de quilômetros, o contorno só do trecho que passa por um prédio, e não a viagem toda procurada de novo.</summary>
    private static List<CellCoord> Patched(WorldState world, IReadOnlyList<CellCoord> usual)
    {
        var path = new List<CellCoord>(usual.Count + 16) { usual[0] };
        for (int i = 1; i < usual.Count; i++)
        {
            int next = i;
            while (next < usual.Count - 1 && !Free(world, usual[next].X, usual[next].Y) && BuildingGroundIndex.Covering(world, usual[next]) is not null) next++;
            if (next > i && Around(world, usual[i - 1], usual[next]) is { } over) path.AddRange(over.Skip(1));
            else for (int k = i; k <= next; k++) path.Add(usual[k]);
            i = next;
        }

        return path;
    }

    /// <summary>#674: por cima da cerca, se isso poupa caminho a quem corre; nulo se a rota de sempre, pelo portão, não é mais longa.</summary>
    private static IReadOnlyList<CellCoord>? OverFences(WorldState world, CellCoord from, CellCoord to, IReadOnlyList<CellCoord> usual)
    {
        if (!StreetRoutes.AnyYard(world)) return null;
        double steps = Escape.Steps(world, usual);
        int dx = Math.Abs(from.X - to.X), dy = Math.Abs(from.Y - to.Y);
        if (Math.Max(dx, dy) > RunCells) // #1369: de uma cidade a outra, a cerca que se pula é a da saída ou a da chegada
        {
            if (usual.Count <= 2 * EndCells + 1) return null; // sem rota (água funda, fora do mapa)
            int cut = usual.Count - 1 - EndCells;
            var leaving = OverFences(world, from, usual[EndCells], [.. usual.Take(EndCells + 1)]);
            var arriving = OverFences(world, usual[cut], to, [.. usual.Skip(cut)]);
            return leaving is null && arriving is null ? null
                : [.. leaving ?? usual.Take(EndCells + 1), .. usual.Skip(EndCells + 1).Take(cut - EndCells - 1), .. arriving ?? usual.Skip(cut)];
        }

        if (steps <= Math.Max(dx, dy) + (Math.Sqrt(2) - 1) * Math.Min(dx, dy) + Escape.HopCells(world)) return null;
        return Around(world, from, to) is { } over && Escape.Fences(world, over) > 0 && Escape.Steps(world, over) < steps ? over : null;
    }

    /// <summary>O menor caminho por células sem prédio, água, poço nem monte de mina, sem cortar canto (A* numa janela; empate pela ordem de descoberta). Na serra
    /// (#308) a subida pesa como na rota de sempre: quem foge contorna a encosta em vez de escalá-la. Nulo se não há.</summary>
    internal static List<CellCoord>? Around(WorldState world, CellCoord from, CellCoord to)
    {
        int x0 = Math.Max(0, Math.Min(from.X, to.X) - Margin), y0 = Math.Max(0, Math.Min(from.Y, to.Y) - Margin);
        int width = Math.Min(world.Map.Width - 1, Math.Max(from.X, to.X) + Margin) - x0 + 1, height = Math.Min(world.Map.Height - 1, Math.Max(from.Y, to.Y) + Margin) - y0 + 1;
        int start = (from.Y - y0) * width + from.X - x0, end = (to.Y - y0) * width + to.X - x0;
        if (width <= 0 || height <= 0 || !Free(world, to.X, to.Y)) return null;

        var cost = new float[width * height]; // 0 = nunca vista; negativa = fechada
        var before = new int[width * height];
        var open = new PriorityQueue<int, (float, int)>();
        int order = 0;
        bool yards = StreetRoutes.AnyYard(world);
        float hop = yards ? (float)Escape.HopCells(world) : 0;
        float climb = world.Map.Geology is null ? 0 : (float)(world.Map.ClimbWeight / world.Map.Cost.Base); // passos por metro subido
        float HeightOf(int x, int y) => climb > 0 && world.Map.TryGetCell(new CellCoord(x, y), out var ground) ? world.Map.ClimbHeight(ground) : 0;
        float Left(int x, int y)
        {
            int dx = Math.Abs(x - to.X), dy = Math.Abs(y - to.Y);
            return Math.Max(dx, dy) + (MathF.Sqrt(2) - 1) * Math.Min(dx, dy);
        }

        cost[start] = 1;
        open.Enqueue(start, (Left(from.X, from.Y), order++));
        while (open.TryDequeue(out int cell, out _))
        {
            float here = cost[cell];
            if (here < 0) continue;
            cost[cell] = -here;
            if (cell == end)
            {
                var path = new List<CellCoord>();
                for (int at = end; ; at = before[at])
                {
                    path.Add(new CellCoord(at % width + x0, at / width + y0));
                    if (at == start) break;
                }

                path.Reverse();
                return path;
            }

            int cx = cell % width, cy = cell / width;
            float level = HeightOf(cx + x0, cy + y0);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int next = ny * width + nx;
                    bool slant = dx != 0 && dy != 0;
                    float total = here + (slant ? MathF.Sqrt(2) : 1);
                    if (climb > 0) total += Math.Max(0, HeightOf(nx + x0, ny + y0) - level) * climb;
                    if (cost[next] != 0 && cost[next] <= total || !Free(world, nx + x0, ny + y0)) continue;
                    if (slant && (!Free(world, nx + x0, cy + y0) || !Free(world, cx + x0, ny + y0))) continue;
                    // #674, #1505: a cerca só encarece, e perguntar por ela é o mais caro da busca: só para a célula que ainda pode melhorar
                    if (yards && StreetRoutes.FenceBetween(world, new CellCoord(cx + x0, cy + y0), new CellCoord(nx + x0, ny + y0)))
                    {
                        total += hop;
                        if (cost[next] != 0 && cost[next] <= total) continue;
                    }

                    cost[next] = total;
                    before[next] = cell;
                    open.Enqueue(next, (total + Left(nx + x0, ny + y0), order++));
                }
        }

        return null;
    }

    /// <summary>A célula dá passagem na rua (sem prédio, água nem chão de mina); a resposta vale enquanto a planta da cidade e as minas não mudam.</summary>
    private static bool Free(WorldState world, int x, int y)
    {
        if (x < 0 || y < 0 || x >= world.Map.Width || y >= world.Map.Height) return false; // fora do mapa não se anda
        var known = world.PosePaths.Passable;
        int at = y * world.Map.Width + x;
        if (known.Length <= at) world.PosePaths.Passable = known = new byte[world.Map.Width * world.Map.Height];
        if (known[at] != 0) return known[at] == 1;
        var cell = new CellCoord(x, y);
        bool free = world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && BuildingGroundIndex.Covering(world, cell) is null && world.Mines?.Keeps(cell) != true;
        known[at] = free ? (byte)1 : (byte)2;
        return free;
    }
}
