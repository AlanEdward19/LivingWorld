using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#1221: o sobe e desce de uma rota no relevo contínuo: quantos metros se sobe e se desce e que
/// parte das células fica em subida e em descida.</summary>
internal sealed record RouteSlope(double UpM, double DownM, double UpShare, double DownShare);

/// <summary>#1221: uma rota mais suave para quem leva carga e quanto ela custa a pé sobre a de sempre (≥ 1).</summary>
internal sealed record GentleRoute(StreetRoute Route, RouteGround Ground, RouteSlope Slope, double Ratio);

public static partial class StreetRoutes
{
    private struct SlopeCount(StreetRouteState state) : ICellVisitor
    {
        private int _seen, _since, _last = -1;
        private float _at;
        public double Up, Down;
        public int UpCells, DownCells, Total;

        public void Visit(int cell)
        {
            if (cell == _last) return; // a emenda de dois trechos
            _last = cell;
            if (_seen++ == 0) { _at = state.Alt[cell]; return; }
            Total++;
            if (++_since == HillTrail.Step) Close();
        }

        public void Close()
        {
            if (_since == 0) return;
            float here = state.Alt[_last];
            if (here > _at) { Up += here - _at; UpCells += _since; }
            else if (here < _at) { Down += _at - here; DownCells += _since; }
            (_at, _since) = (here, 0);
        }
    }

    /// <summary>O sobe e desce da rota, contado uma vez por rota guardada; nulo sem relevo contínuo (vale o desnível das pontas).</summary>
    internal static RouteSlope? SlopeOf(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination) return null;
        var state = StateOf(world);
        return !state.Relief || Index(state, origin) < 0 || Index(state, destination) < 0 ? null
            : SlopeOf(state, Get(world, origin, destination), origin, destination);
    }

    private static RouteSlope SlopeOf(StreetRouteState state, StreetRoute route, CellCoord origin, CellCoord destination)
    {
        if (route.Slope is { } known) return known;
        var count = new SlopeCount(state);
        EachCell(state, route, origin, destination, ref count);
        count.Close();
        double total = Math.Max(1, count.Total);
        return route.Slope = new RouteSlope(count.Up, count.Down, count.UpCells / total, count.DownCells / total);
    }

    /// <summary>As rotas menos íngremes entre os dois lugares (pelo campo e pela rede de caminhos), procuradas uma vez por rota guardada: só no
    /// relevo contínuo e com subida ou descida no caminho.</summary>
    internal static GentleRoute[] GentleOf(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination) return [];
        var state = StateOf(world);
        if (!state.Relief || Index(state, origin) < 0 || Index(state, destination) < 0) return [];
        var route = Get(world, origin, destination);
        return route.Gentle ??= Gentle(world, state, route, origin, destination);
    }

    private static GentleRoute[] Gentle(WorldState world, StreetRouteState state, StreetRoute route, CellCoord origin, CellCoord destination)
    {
        if (route.Internal || route.Blocked || route.A < 0 || route.B < 0 || route.Cost <= 0) return [];
        var was = SlopeOf(state, route, origin, destination);
        double climbed = was.UpM + was.DownM - Math.Abs(state.Alt[route.B] - state.Alt[route.A]);
        if (climbed <= HillTrail.WorthClimbM) return []; // só o desnível das pontas: caminho nenhum o tira
        List<GentleRoute>? found = null;
        void Try(int[]? trail, bool streets)
        {
            if (trail is null || DeepWater.Cuts(state, trail)) return;
            var (cost, water, off) = streets ? StreetsCost(state, trail) : TrailCost(state, trail);
            var other = new StreetRoute { Cost = cost, Water = water, OffNet = off, A = route.A, B = route.B, Trail = trail, ByStreets = streets };
            var slope = SlopeOf(state, other, origin, destination);
            if (slope.UpM + slope.DownM >= was.UpM + was.DownM) return; // não é mais suave
            (found ??= []).Add(new GentleRoute(other, GroundOf(world, state, other, origin, destination), slope, Math.Max(1, cost / route.Cost)));
        }
        Try(HillTrail.FindGentle(state, route.A, route.B), streets: false);
        Try(ByGentleStreets(state, route.A, route.B), streets: true);
        return found is null ? [] : [.. found];
    }

    private static bool Beside(StreetRouteState state, int a, int b) =>
        Math.Abs(a % state.W - b % state.W) <= 1 && Math.Abs(a / state.W - b / state.W) <= 1;

    /// <summary>O custo a pé de uma ida pela rede, célula a célula: o passo da rede é o da lista de vizinhos; as pontas, a reta de sempre.</summary>
    private static (double Cost, int Water, int OffNet) StreetsCost(StreetRouteState state, int[] trail)
    {
        double cost = 0;
        int water = 0, off = 0;
        for (int i = 1; i < trail.Length; i++)
        {
            int a = trail[i - 1], b = trail[i], from = state.NetId[a], to = state.NetId[b];
            if (from >= 0 && to >= 0 && Beside(state, a, b))
            {
                int j = state.AdjStart[from], end = state.AdjStart[from + 1];
                while (j < end && state.AdjNode[j] != to) j++;
                if (j < end) { cost += state.AdjCost[j] + LegClimb(state, a, b); continue; }
            }
            var part = Line(state, a, b);
            cost += part.Cost + (part.Yard ? BendExtra(state, a, b) : 0);
            water += WaterOf(state, a, b, part);
            off += OffNetOf(state, a, b, part);
        }
        return (cost, water, off);
    }

    /// <summary>O trecho menos íngreme pela rede de caminhos (Dijkstra na lista de vizinhos, empate pela célula), com as pontas; nulo se a rede não liga as duas.</summary>
    private static int[]? ByGentleStreets(StreetRouteState state, int a, int b)
    {
        if (!state.AnyNet || a == b) return null;
        int e = state.Entry[a], x = state.Entry[b];
        if (e < 0 || x < 0 || e == x || state.NetId[e] < 0 || state.NetId[x] < 0 || state.Comp[e] != state.Comp[x]) return null;
        int start = state.NetId[e], goal = state.NetId[x];
        var cost = new double[state.NetCount];
        var prev = new int[state.NetCount];
        Array.Fill(cost, double.PositiveInfinity);
        var queue = state.Queue;
        queue.Clear();
        (cost[start], prev[start]) = (0, -1);
        queue.Enqueue(start, (0, start));
        while (queue.TryDequeue(out int at, out var priority) && at != goal)
        {
            if (priority.Item1 > cost[at]) continue; // entrada velha
            float here = state.Alt[state.NetCell[at]];
            for (int j = state.AdjStart[at]; j < state.AdjStart[at + 1]; j++)
            {
                int next = state.AdjNode[j];
                double rise = state.Alt[state.NetCell[next]] - here;
                // o passo já leva metade do desnível nos dois sentidos; aqui, o que pesa a mais em quem leva carga
                double there = cost[at] + state.AdjCost[j] + HillTrail.LadenHours(rise > 0 ? rise : 0, rise < 0 ? -rise : 0);
                if (there >= cost[next]) continue;
                (cost[next], prev[next]) = (there, at);
                queue.Enqueue(next, (there, next));
            }
        }
        if (double.IsPositiveInfinity(cost[goal])) return null;
        var cells = new List<int>();
        if (b != x) cells.Add(b);
        for (int c = goal; c >= 0; c = prev[c]) cells.Add(state.NetCell[c]);
        if (a != e) cells.Add(a);
        cells.Reverse();
        return [.. cells];
    }
}
