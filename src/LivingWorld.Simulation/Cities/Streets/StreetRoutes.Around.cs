using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#653: o caminho a pé que contorna os prédios, para quem é desenhado andando nele.</summary>
public static partial class StreetRoutes
{
    private const int AroundMargin = 24, AroundMaxCells = 20_000; // células em volta do trecho em que se procura a volta, e o teto de abertas

    /// <summary>A volta já achada de cada rota, enquanto os prédios de pé são os mesmos (<see cref="WorldState.GroundCover"/>).</summary>
    private sealed record Around(BuildingGroundIndex.Snapshot? Cover, IReadOnlyList<CellCoord> Cells, double Longer);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CellCoord>, Around> Arounds = new();

    /// <summary>#653: a rota <paramref name="path"/> (a de <see cref="PathOf"/>) sem passar por dentro de prédio que não é o da saída nem o da
    /// chegada. A rota só conta o prédio novo na virada do mês, e fora das ruas cobra a volta do solto (<see cref="Line"/>) com as células da
    /// reta: aqui valem os prédios de pé agora (<see cref="BuildingGroundIndex"/>, os da tela). Do último chão antes do primeiro prédio ao
    /// primeiro chão depois do último, o trecho é refeito pela volta mais curta, achada uma vez por rota e planta. O tempo e a
    /// pose da viagem são os da rota, menos na ida ao posto de trabalho (#772): nela valem os da volta. A mesma lista se nada a cruza; vazia se não há volta (pátio fechado).</summary>
    internal static IReadOnlyList<CellCoord> AroundBuildings(WorldState world, IReadOnlyList<CellCoord> path)
    {
        return AroundOf(world, path)?.Cells ?? path;
    }

    /// <summary>#772: quantas vezes a volta é mais comprida que a rota (1 sem prédio no meio, ou sem volta).</summary>
    internal static double AroundLonger(WorldState world, IReadOnlyList<CellCoord> path) => AroundOf(world, path)?.Longer ?? 1;

    private static Around? AroundOf(WorldState world, IReadOnlyList<CellCoord> path)
    {
        if (!world.StreetsOn || path.Count < 3) return null;
        long ownO = OwnerAt(world, path[0]), ownD = OwnerAt(world, path[^1]); // confere a foto dos prédios
        var cover = world.GroundCover;
        if (Arounds.TryGetValue(path, out var known) && ReferenceEquals(known.Cover, cover)) return known;
        var cells = Go(world, path, ownO, ownD);
        known = new Around(cover, cells, ReferenceEquals(cells, path) || cells.Count == 0 ? 1 : Math.Max(1, Length(cells) / Length(path)));
        Arounds.AddOrUpdate(path, known);
        return known;
    }

    private static double Length(IReadOnlyList<CellCoord> cells)
    {
        double sum = 0;
        for (int i = 1; i < cells.Count; i++) sum += cells[i].X != cells[i - 1].X && cells[i].Y != cells[i - 1].Y ? Math.Sqrt(2) : 1;
        return sum;
    }

    private static long OwnerAt(WorldState world, CellCoord cell) => BuildingGroundIndex.Covering(world, cell)?.Id.Value ?? 0;

    private static IReadOnlyList<CellCoord> Go(WorldState world, IReadOnlyList<CellCoord> path, long ownO, long ownD)
    {
        int first = -1, last = -1;
        for (int i = 1; i < path.Count - 1; i++)
        {
            long owner = OwnerAt(world, path[i]);
            if (owner == 0 || owner == ownO || owner == ownD) continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return path;
        var state = StateOf(world);
        int from = Index(state, path[first - 1]), to = Index(state, path[last + 1]);
        if (from < 0 || to < 0 || Detour(world, state, from, to, ownO, ownD) is not { } around) return [];
        var result = new List<CellCoord>(path.Count + around.Count);
        for (int i = 0; i < first - 1; i++) result.Add(path[i]);
        foreach (int c in around) result.Add(new CellCoord(c % state.W, c / state.W));
        for (int i = last + 2; i < path.Count; i++) result.Add(path[i]);
        return result;
    }

    /// <summary>A* de 8 vizinhos no chão livre (e, caro, dentro do prédio de uma das pontas, para sair dele), sem cortar quina;
    /// o empate sai pela célula, sem sorteio. Fora do caminho e na água o passo pesa mais. Nulo sem volta na janela ou no teto.</summary>
    private static List<int>? Detour(WorldState world, StreetRouteState state, int from, int to, long ownO, long ownD)
    {
        int w = state.W, tx = to % w, ty = to / w;
        int x0 = Math.Max(0, Math.Min(from % w, tx) - AroundMargin), x1 = Math.Min(w - 1, Math.Max(from % w, tx) + AroundMargin);
        int y0 = Math.Max(0, Math.Min(from / w, ty) - AroundMargin), y1 = Math.Min(state.H - 1, Math.Max(from / w, ty) + AroundMargin);
        int span = x1 - x0 + 1, opened = 0;
        int Local(int c) => (c / w - y0) * span + c % w - x0;
        int Left(int c)
        {
            int dx = Math.Abs(c % w - tx), dy = Math.Abs(c / w - ty);
            return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
        }
        // #772: a busca corre também na saída de quem vai ao trabalho: a foto dos prédios é lida uma vez, e os vetores são os da busca anterior
        var cover = world.GroundCover;
        var mines = world.Mines;
        long Own(int x, int y) => cover is not null && new CellCoord(x, y) is var cell && cover.Covers(cell) ? cover.First.GetValueOrDefault(cell)?.Id.Value ?? 0 : 0;
        int size = span * (y1 - y0 + 1);
        if (_cost is null || _cost.Length < size) (_cost, _back) = (new int[size], new int[size]);
        int[] cost = _cost, back = _back!;
        Array.Fill(cost, int.MaxValue, 0, size);
        var open = _open ??= new();
        open.Clear();
        cost[Local(from)] = 0;
        open.Enqueue(from, (Left(from), from));
        while (open.TryDequeue(out int at, out var rank))
        {
            if (at == to)
            {
                var cells = new List<int> { to };
                while (cells[^1] != from) cells.Add(back[Local(cells[^1])]);
                cells.Reverse();
                return cells;
            }
            int spent = cost[Local(at)];
            if (rank.Total != spent + Left(at)) continue; // já saiu por um caminho mais curto
            if (++opened > AroundMaxCells) return null;
            long here = Own(at % w, at / w);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = at % w + dx, y = at / w + dy;
                    if ((dx == 0 && dy == 0) || x < x0 || x > x1 || y < y0 || y > y1) continue;
                    int next = y * w + x;
                    long owner = Own(x, y);
                    if (owner != 0 && owner != ownO && owner != ownD) continue;
                    if (next != to && mines?.Keeps(new CellCoord(x, y)) == true) continue; // #308: a volta do prédio não entra no poço nem no monte
                    if (dx != 0 && dy != 0 && (owner != here || Own(x, at / w) != here || Own(at % w, y) != here
                        || (mines is not null && (mines.Keeps(new CellCoord(x, at / w)) || mines.Keeps(new CellCoord(at % w, y)))))) continue; // a diagonal só com as quatro células da quina do mesmo dono, e nenhuma dos lados na mina
                    int step = dx != 0 && dy != 0 ? 14 : 10;
                    int total = spent + step + (state.Net[next] ? 0 : step / 5) + (owner != 0 ? 20 * step : 0) + (state.Water[next] ? 10 * step : 0);
                    if (total >= cost[Local(next)]) continue;
                    cost[Local(next)] = total;
                    back[Local(next)] = at;
                    open.Enqueue(next, (total + Left(next), next));
                }
        }
        return null;
    }

    [ThreadStatic] private static int[]? _cost, _back;
    [ThreadStatic] private static PriorityQueue<int, (int Total, int Cell)>? _open;
}
