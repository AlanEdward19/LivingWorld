using LivingWorld.Domain.Geography.Map;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#184: a água funda na rota. Quem anda não a cruza: ou dá a volta (pelo vau, pela ponte, pela margem seca), ou não chega. A busca é célula a
/// célula, com o mesmo custo da rede de caminhos (terreno × superfície, subida, vau), e só roda quando a reta entre as pontas corta água funda.</summary>
internal static class DeepWater
{
    /// <summary>O custo, em horas, de um lugar aonde não se chega a pé: perde de qualquer outro e passa de todo limite de "é longe?".</summary>
    internal const double Unreachable = 1e6;

    private static readonly (int Dx, int Dy, double Len)[] Sides =
    [
        (1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1),
        (1, 1, 1.4142135623730951), (1, -1, 1.4142135623730951), (-1, 1, 1.4142135623730951), (-1, -1, 1.4142135623730951),
    ];

    /// <summary>As células fundas do mapa: a mais de <paramref name="shore"/> passos (8 vizinhos) da célula seca mais perto; a borda do mapa não é margem.</summary>
    internal static bool[] Of(bool[] water, int w, int h, int shore)
    {
        var steps = new int[water.Length];
        var queue = new Queue<int>();
        for (int i = 0; i < water.Length; i++)
            if (water[i]) steps[i] = int.MaxValue; else queue.Enqueue(i);
        while (queue.TryDequeue(out int at))
        {
            int x = at % w, y = at / w;
            foreach (var (dx, dy, _) in Sides)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int n = ny * w + nx;
                if (steps[n] != int.MaxValue) continue;
                steps[n] = steps[at] + 1;
                queue.Enqueue(n);
            }
        }
        var deep = new bool[water.Length];
        for (int i = 0; i < deep.Length; i++) deep[i] = steps[i] > shore;
        return deep;
    }

    /// <summary>Refaz o que a ponte muda, com a superfície e os prédios de agora: calçamento em cima d'água é ponte (não é funda nem vau).</summary>
    internal static void Refresh(StreetRouteState state)
    {
        if (state.Rules.Crossing is not { } rules) { state.AnyDeep = state.AnyBridge = false; state.DeepFrom = -1; return; }
        if (state.DeepFrom != rules.DeepFromShoreCells)
        {
            state.DeepMap = Of(state.Water, state.W, state.H, rules.DeepFromShoreCells);
            state.DeepFrom = rules.DeepFromShoreCells;
        }
        if (state.Deep.Length != state.DeepMap.Length) state.Deep = new bool[state.DeepMap.Length];
        state.AnyDeep = state.AnyBridge = false;
        for (int i = 0; i < state.Deep.Length; i++)
        {
            bool bridge = state.Water[i] && state.Net[i];
            if (bridge) { state.Wade[i] = false; state.AnyBridge = true; }
            state.AnyDeep |= state.Deep[i] = state.DeepMap[i] && !bridge;
        }
        state.DeepParts = null;
    }

    /// <summary>A reta entre as duas células (as pontas inclusive) toca água funda, ou passa na quina entre duas.</summary>
    internal static bool Cuts(StreetRouteState state, int a, int b)
    {
        if (!state.AnyDeep) return false;
        var deep = state.Deep;
        if (deep[a] || deep[b]) return true;
        int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay), sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, steps = dx + dy, error = dx - dy;
        dx *= 2; dy *= 2;
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            if (deep[y * state.W + x]) return true;
        }
        return false;
    }

    /// <summary>Algum lance da trilha corta água funda.</summary>
    internal static bool Cuts(StreetRouteState state, int[] trail)
    {
        for (int i = 1; i < trail.Length; i++) if (Cuts(state, trail[i - 1], trail[i])) return true;
        return false;
    }

    /// <summary>Chega-se a pé de uma célula à outra sem cruzar água funda. Contado uma vez por rede (o rótulo do pedaço de chão de cada célula).</summary>
    internal static bool Connected(StreetRouteState state, int a, int b)
    {
        if (!state.AnyDeep) return true;
        var parts = state.DeepParts ??= Parts(state);
        return parts[a] >= 0 && parts[a] == parts[b];
    }

    private static int[] Parts(StreetRouteState state)
    {
        var parts = new int[state.Deep.Length];
        Array.Fill(parts, -1);
        var stack = new Stack<int>();
        int label = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] >= 0 || state.Deep[i]) continue;
            parts[i] = label;
            stack.Push(i);
            while (stack.TryPop(out int at))
                foreach (var (dx, dy, _) in Sides)
                    if (Step(state, at, dx, dy, state.Deep) is var n and >= 0 && parts[n] < 0) { parts[n] = label; stack.Push(n); }
            label++;
        }
        return parts;
    }

    /// <summary>A célula vizinha, ou −1 se o passo sai do mapa, cai em <paramref name="barred"/> ou passa na quina dela.</summary>
    private static int Step(StreetRouteState state, int at, int dx, int dy, bool[] barred)
    {
        int x = at % state.W + dx, y = at / state.W + dy;
        if (x < 0 || y < 0 || x >= state.W || y >= state.H) return -1;
        int n = y * state.W + x;
        if (barred[n]) return -1;
        return dx != 0 && dy != 0 && (barred[at + dx] || barred[at + dy * state.W]) ? -1 : n;
    }

    /// <summary>Os pontos da volta mais barata entre as duas células, pontas inclusive; nulo quando não se chega.</summary>
    internal static int[]? Around(StreetRouteState state, int a, int b) =>
        a != b && Connected(state, a, b) && Search(state, a, b, bridgeCell: null) is { } path ? Straighten(state, path) : null;

    /// <summary>O caminho célula a célula que pode pôr ponte na água funda, pagando <paramref name="bridgeCell"/> por célula d'água nova: onde a ponte
    /// nasceria. Nulo quando não há.</summary>
    internal static List<int>? WithBridge(StreetRouteState state, int a, int b, double bridgeCell) => Search(state, a, b, bridgeCell);

    private static List<int>? Search(StreetRouteState state, int a, int b, double? bridgeCell)
    {
        int stamp = ++state.Stamp;
        if (stamp == int.MaxValue) { Array.Clear(state.Seen); state.Stamp = stamp = 1; }
        var g = state.G; var prev = state.Prev; var seen = state.Seen;
        int w = state.W, bx = b % w, by = b / w;
        double least = state.MinTerrain;
        double lowest = Math.Min(1.0, Math.Min(Math.Min(state.Rules.TrailPm, state.Rules.DirtPm), Math.Min(state.Rules.GravelPm, state.Rules.StonePm)) / 1000.0);
        double unit = state.Base * least * lowest * (1 - 1e-9);
        double over = state.Base * state.Rules.OverPm / 1000.0, around = state.Base * state.Rules.DetourPm / 1000.0;
        var barred = bridgeCell is null ? state.Deep : null;
        var queue = state.Queue;
        queue.Clear();
        seen[a] = stamp; g[a] = 0; prev[a] = -1;
        queue.Enqueue(a, (Floor(a), a));
        while (queue.TryDequeue(out int at, out var priority))
        {
            if (at == b)
            {
                var path = new List<int>();
                for (int c = b; c >= 0; c = prev[c]) path.Add(c);
                path.Reverse();
                return path;
            }
            if (priority.Item1 > g[at] + Floor(at) + 1e-12) continue; // entrada velha
            foreach (var (dx, dy, len) in Sides)
            {
                int n;
                if (barred is not null) n = Step(state, at, dx, dy, barred);
                else
                {
                    int x = at % w + dx, y = at / w + dy;
                    n = x < 0 || y < 0 || x >= w || y >= state.H ? -1 : y * w + x;
                    if (n >= 0 && dx != 0 && dy != 0 && (state.Water[n] || state.Water[at])) n = -1; // a ponte sai reta da margem
                }
                if (n < 0) continue;
                double cost = g[at] + state.Base * len * (state.Terrain[at] + state.Terrain[n]) * 0.5 * (state.Factor[at] + state.Factor[n]) * 0.5
                    + Math.Max(0, state.Alt[n] - state.Alt[at]) * state.AltWeight;
                if (state.Wade[n]) cost += bridgeCell ?? Math.Max(state.FordPerCell, state.FordHours);
                if (state.Kind[n] != 0 && state.Owner[n] != state.Owner[at]) cost += state.Kind[n] == 1 ? around : over;
                if (seen[n] == stamp && cost >= g[n]) continue;
                seen[n] = stamp; g[n] = cost; prev[n] = at;
                queue.Enqueue(n, (cost + Floor(n), n));
            }
        }
        return null;

        double Floor(int c)
        {
            int ddx = Math.Abs(c % w - bx), ddy = Math.Abs(c / w - by);
            return unit * (Math.Max(ddx, ddy) + 0.41421356237309515 * Math.Min(ddx, ddy));
        }
    }

    /// <summary>Guarda só as quinas do caminho: cada lance é uma reta das que a busca andou, então o custo é o dela e nenhum lance corta água funda.</summary>
    private static int[] Straighten(StreetRouteState state, List<int> path)
    {
        var kept = new List<int> { path[0] };
        for (int i = 1; i < path.Count - 1; i++)
            if (path[i] - path[i - 1] != path[i + 1] - path[i]) kept.Add(path[i]);
        kept.Add(path[^1]);
        return [.. kept];
    }
}
