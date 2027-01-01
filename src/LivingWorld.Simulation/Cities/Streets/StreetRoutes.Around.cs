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
    /// primeiro chão depois do último, o trecho é refeito por uma volta curta, achada uma vez por rota e planta. Vale para a
    /// ida ao posto de trabalho (#772: o desenho, a pose e o tempo) e para o caminho da entrada ao posto; as outras viagens seguem a rota. A mesma lista se nada a cruza; vazia se não há volta (pátio fechado).</summary>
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

    internal static double Length(IReadOnlyList<CellCoord> cells)
    {
        double sum = 0;
        for (int i = 1; i < cells.Count; i++) sum += cells[i].X != cells[i - 1].X && cells[i].Y != cells[i - 1].Y ? Math.Sqrt(2) : 1;
        return sum;
    }

    private const long Nobody = -1; // o primeiro prédio do mundo tem o número 0

    private static long OwnerAt(WorldState world, CellCoord cell) => BuildingGroundIndex.Covering(world, cell)?.Id.Value ?? Nobody;

    private static IReadOnlyList<CellCoord> Go(WorldState world, IReadOnlyList<CellCoord> path, long ownO, long ownD)
    {
        int first = -1, last = -1;
        for (int i = 1; i < path.Count - 1; i++)
        {
            long owner = OwnerAt(world, path[i]);
            if (owner == Nobody || owner == ownO || owner == ownD) continue;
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
    /// o empate sai por quem entrou por último, sem sorteio. Fora do caminho e na água o passo pesa mais. Nulo sem volta na janela ou no teto.</summary>
    private static List<int>? Detour(WorldState world, StreetRouteState state, int from, int to, long ownO, long ownD)
    {
        int w = state.W, tx = to % w, ty = to / w;
        int x0 = Math.Max(0, Math.Min(from % w, tx) - AroundMargin), x1 = Math.Min(w - 1, Math.Max(from % w, tx) + AroundMargin);
        int y0 = Math.Max(0, Math.Min(from / w, ty) - AroundMargin), y1 = Math.Min(state.H - 1, Math.Max(from / w, ty) + AroundMargin);
        int span = x1 - x0 + 1, opened = 0;
        int Local(int c) => (c / w - y0) * span + c % w - x0;
        int Left(int c) // o passo fora do caminho (12, e 16 na diagonal): no campo e no quintal é a conta certa, e sobre a rua passa dela em no máximo um quinto
        {
            int dx = Math.Abs(c % w - tx), dy = Math.Abs(c / w - ty);
            return 12 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
        }
        // #772 (custo): a busca corre também na saída de quem vai ao trabalho: os vetores são os da busca anterior, o chão de cada célula é perguntado uma vez,
        // o vizinho que já tem caminho tão curto sai antes de qualquer pergunta, e a fila é de baldes (custos inteiros e pequenos)
        var cover = world.GroundCover;
        var mines = world.Mines;
        int size = span * (y1 - y0 + 1);
        if (_cost is null || _cost.Length < size) (_cost, _back, _ground) = (new int[size], new int[size], new byte[size]);
        int[] cost = _cost, back = _back!;
        byte[] ground = _ground!;
        Array.Fill(cost, int.MaxValue, 0, size);
        Array.Clear(ground, 0, size);
        byte Ground(int x, int y)
        {
            ref byte known = ref ground[(y - y0) * span + x - x0];
            if (known != 0) return known;
            var cell = new CellCoord(x, y);
            long owner = cover is not null && cover.Covers(cell) ? cover.First.GetValueOrDefault(cell)?.Id.Value ?? Nobody : Nobody;
            known = owner == Nobody ? Open : owner == ownO ? AtStart : owner == ownD ? AtEnd : Closed;
            if (mines?.Keeps(cell) == true) known |= Mine; // #308: a volta do prédio não entra no poço nem no monte
            return known;
        }
        var open = _open ??= new();
        open.Clear(Left(from));
        cost[Local(from)] = 0;
        open.Add(from, Left(from));
        while (open.Take(out int at, out int rank))
        {
            if (at == to)
            {
                var cells = new List<int> { to };
                while (cells[^1] != from) cells.Add(back[Local(cells[^1])]);
                cells.Reverse();
                return cells;
            }
            int ax = at % w, ay = at / w, spent = cost[(ay - y0) * span + ax - x0];
            if (rank != spent + Left(at)) continue; // já saiu por um caminho mais curto
            if (++opened > AroundMaxCells) return null;
            int here = Ground(ax, ay) & ~Mine;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = ax + dx, y = ay + dy;
                    if ((dx == 0 && dy == 0) || x < x0 || x > x1 || y < y0 || y > y1) continue;
                    int local = (y - y0) * span + x - x0, step = dx != 0 && dy != 0 ? 14 : 10;
                    if (spent + step >= cost[local]) continue;
                    int next = y * w + x, owner = Ground(x, y);
                    if ((owner & Mine) != 0)
                    {
                        if (next != to) continue;
                        owner &= ~Mine;
                    }
                    if (owner == Closed) continue;
                    if (dx != 0 && dy != 0 && (owner != here || Ground(x, ay) != here || Ground(ax, y) != here || state.Kind[ay * w + x] == Fenced || state.Kind[y * w + ax] == Fenced)) continue; // a diagonal só com as quatro células da quina do mesmo dono, e nenhuma dos lados na mina; #674: nem a quina da cerca, e o quintal dos outros só sem outro jeito
                    int total = spent + step + (state.Net[next] ? 0 : step / 5) + (owner != Open || state.Kind[next] == Fenced ? 20 * step : 0) + (state.Water[next] ? 10 * step : 0);
                    if (total >= cost[local]) continue;
                    cost[local] = total;
                    back[local] = at;
                    open.Add(next, total + Left(next));
                }
        }
        return null;
    }

    /// <summary>O chão de uma célula na busca: livre, do prédio da saída, do da chegada ou de outro; e se é da mina.</summary>
    private const byte Open = 1, AtStart = 2, AtEnd = 3, Closed = 4, Mine = 8;

    /// <summary>A fila da busca: um balde por custo, em roda. Serve porque o custo de quem sai quase não cai (2 por passo sobre a rua) e um passo nunca
    /// soma mais que a roda (no pior, 14 na diagonal, 2 fora do caminho, 280 dentro de prédio, 140 na água e 16 de volta atrás).</summary>
    private sealed class Buckets
    {
        private const int Wheel = 512;
        private readonly int[] _heads = new int[Wheel];
        private (int Cell, int Next)[] _items = new (int, int)[1024];
        private int _count, _left, _at;

        public void Clear(int at)
        {
            Array.Fill(_heads, -1);
            (_count, _left, _at) = (0, 0, at);
        }

        public void Add(int cell, int total)
        {
            if (_count == _items.Length) Array.Resize(ref _items, 2 * _count);
            ref int head = ref _heads[total & (Wheel - 1)];
            _items[_count] = (cell, head);
            head = _count++;
            _left++;
            if (total < _at) _at = total; // o passo sobre a rua custa menos que o previsto
        }

        public bool Take(out int cell, out int total)
        {
            (cell, total) = (0, 0);
            if (_left == 0) return false;
            while (_heads[_at & (Wheel - 1)] < 0) _at++;
            ref int head = ref _heads[_at & (Wheel - 1)];
            (cell, head) = _items[head];
            total = _at;
            _left--;
            return true;
        }
    }

    [ThreadStatic] private static int[]? _cost, _back;
    [ThreadStatic] private static byte[]? _ground;
    [ThreadStatic] private static Buckets? _open;
}
