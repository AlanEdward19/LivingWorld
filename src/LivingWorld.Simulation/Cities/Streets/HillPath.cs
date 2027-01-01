using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#308: por onde o corpo passa no mundo com relevo, sobre a rota de sempre: dá a volta no poço e no monte de rejeito, e entra e sai da
/// gruta pela boca, pela galeria. Só o desenho e a pose do caminho; o tempo da ida é o da rota.</summary>
internal static class HillPath
{
    /// <summary>O chão por onde ninguém passa: a mina e a água mais funda do que se anda.</summary>
    private readonly record struct Closed(MineLedger? Mines, MapGeology? Ground)
    {
        public bool Keeps(CellCoord cell) => Mines?.Keeps(cell) == true || Ground?.IsDeepSea(cell) == true;
    }

    /// <summary>Folga da caixa em que se procura a volta (células).</summary>
    private const int Slack = 3;

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    internal static IReadOnlyList<CellCoord> Of(WorldState world, MapGeology g, CellCoord origin, CellCoord destination, bool stairs = false)
    {
        if (g.IsDeepSea(origin)) // #1427: quem caiu no fundo vai primeiro à beira mais perto, e dali segue
        {
            List<CellCoord> ashore = [origin, .. g.WayAshore(origin)];
            if (g.IsDeepSea(ashore[^1])) return ashore;
            foreach (var cell in Of(world, g, ashore[^1], destination, stairs)) Add(ashore, cell);
            return ashore;
        }
        var from = BedOf(world, g, origin);
        var to = BedOf(world, g, destination);
        if (from is null && to is null) return AroundClosed(world, StreetRoutes.GroundPathOf(world, origin, destination, stairs), stairs);
        var path = new List<CellCoord>();
        if (from is { } a && to is { } b && a.Cave == b.Cave) // de um lugar a outro da mesma gruta: sem sair
        {
            var (back, on) = (a.Cave.Ways[a.Bed], b.Cave.Ways[b.Bed]);
            int shared = 0;
            while (shared < back.Length && shared < on.Length && back[shared] == on[shared]) shared++;
            for (int i = back.Length - 1; i >= shared - 1; i--) path.Add(back[i]);
            for (int i = shared; i < on.Length; i++) path.Add(on[i]);
            return path;
        }
        CellCoord start = origin, end = destination;
        if (from is { } leaving)
        {
            var way = leaving.Cave.Ways[leaving.Bed];
            for (int i = way.Length - 1; i >= 0; i--) path.Add(way[i]);
            AddStep(path, leaving.Cave.Mouth, leaving.Cave.Front);
            start = leaving.Cave.Front;
        }
        if (to is { } entering) end = entering.Cave.Front;
        if (start == end) Add(path, start);
        else foreach (var cell in AroundClosed(world, StreetRoutes.GroundPathOf(world, start, end, stairs), stairs)) Add(path, cell);
        if (to is { } into)
        {
            AddStep(path, into.Cave.Front, into.Cave.Mouth);
            foreach (var cell in into.Cave.Ways[into.Bed]) Add(path, cell);
        }
        return path;
    }

    /// <summary>O lugar de gruta da célula; com casa em cima, a célula é da casa.</summary>
    internal static (Cave Cave, int Bed)? BedOf(WorldState world, MapGeology g, CellCoord cell) =>
        g.BedAt(cell) is { } found && !BuildingGroundIndex.Covered(world, cell) ? found : null;

    private static void Add(List<CellCoord> path, CellCoord cell)
    {
        if (path.Count == 0 || path[^1] != cell) path.Add(cell);
    }

    /// <summary>A célula do meio entre a boca e a frente dela (a dois passos).</summary>
    private static void AddStep(List<CellCoord> path, CellCoord a, CellCoord b)
    {
        Add(path, a);
        Add(path, new CellCoord((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        Add(path, b);
    }

    /// <summary>Troca cada trecho sobre chão de mina, ou mar fundo (#1427), pela volta mais curta em volta dele. Quem já está ali sai andando; destino tomado pela mina, ou
    /// cercado por ela, não se alcança: o caminho acaba na última célula livre, e ninguém atravessa.</summary>
    private static IReadOnlyList<CellCoord> AroundClosed(WorldState world, IReadOnlyList<CellCoord> path, bool stairs)
    {
        if (world.Mines is null && world.Map.Geology is not { HasSea: true }) return path;
        var closed = new Closed(world.Mines, world.Map.Geology);
        if (!stairs) path = OffCorners(world, closed, path);
        int first = 0;
        while (first < path.Count && !closed.Keeps(path[first])) first++;
        if (first == path.Count) return path;
        var result = new List<CellCoord>(path.Count + 8);
        for (int i = 0; i < path.Count; i++)
        {
            if (!closed.Keeps(path[i]) || i == 0) { Add(result, path[i]); continue; }
            int last = i;
            while (last < path.Count && closed.Keeps(path[last])) last++;
            if (closed.Keeps(path[i - 1])) // a origem é na mina
            {
                for (; i < last; i++) Add(result, path[i]);
                i--;
                continue;
            }
            // a mina só toma chão com volta livre (MineSpoil.FreeAround, MineLedger.KeepsClear); a ponta cercada é a rede de segurança
            if (last == path.Count || Around(world, closed, path, i - 1, last) is not { } around) return result;
            foreach (var cell in stairs ? around.Way : Slanted(world, closed, around.Way)) Add(result, cell);
            i = around.End;
        }
        return result;
    }

    /// <summary>#660: o passo em diagonal que raspa a quina da mina vira dois retos: pela célula livre do lado; com mina (ou parede) dos dois
    /// lados, pela da mina, e a volta em torno dela é procurada como a das outras. A mesma lista se nenhum raspa.</summary>
    private static IReadOnlyList<CellCoord> OffCorners(WorldState world, Closed closed, IReadOnlyList<CellCoord> path)
    {
        List<CellCoord>? result = null;
        for (int i = 1; i < path.Count; i++)
        {
            CellCoord a = path[i - 1], b = path[i], byX = new(b.X, a.Y), byY = new(a.X, b.Y);
            bool diagonal = Math.Abs(a.X - b.X) == 1 && Math.Abs(a.Y - b.Y) == 1;
            if (diagonal && (closed.Keeps(byX) || closed.Keeps(byY)))
            {
                result ??= [.. path.Take(i)];
                result.Add(!closed.Keeps(byX) && Open(world, byX) ? byX : !closed.Keeps(byY) && Open(world, byY) ? byY : closed.Keeps(byX) ? byX : byY);
            }
            result?.Add(b);
        }
        return result ?? path;
    }

    /// <summary>#660: a volta, achada em passos retos, andada em diagonal onde as quatro células da quina são chão livre.</summary>
    private static List<CellCoord> Slanted(WorldState world, Closed closed, List<CellCoord> way)
    {
        bool Free(CellCoord cell) => !closed.Keeps(cell) && Open(world, cell);
        var result = new List<CellCoord>(way.Count);
        for (int i = 0; i < way.Count; i++)
        {
            result.Add(way[i]);
            if (i + 2 >= way.Count) continue;
            CellCoord a = way[i], b = way[i + 2];
            if (Math.Abs(a.X - b.X) == 1 && Math.Abs(a.Y - b.Y) == 1 && Free(a) && Free(b) && Free(new(a.X, b.Y)) && Free(new(b.X, a.Y))) i++;
        }
        return result;
    }

    /// <summary>A volta entre as células <paramref name="from"/> e <paramref name="to"/> da rota. Se a rota sai do monte direto dentro de um prédio (ou da
    /// água), a volta vai até onde ela pisa de novo no chão livre; se não pisa mais (o destino é ali), entra por onde a rota entrava.</summary>
    private static (List<CellCoord> Way, int End)? Around(WorldState world, Closed closed, IReadOnlyList<CellCoord> path, int from, int to)
    {
        int free = to;
        while (free < path.Count && (closed.Keeps(path[free]) || !Open(world, path[free]))) free++;
        if (free < path.Count && Detour(world, closed, path[from], path[free], openOnly: true) is { } clear) return (clear, free);
        return Detour(world, closed, path[from], path[to], openOnly: false) is { } way ? (way, to) : null;
    }

    private static bool Open(WorldState world, CellCoord cell) =>
        world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && !BuildingGroundIndex.Covered(world, cell) && StreetRoutes.YardOwnerAt(world, cell) is null; // #674: nem por dentro de quintal

    private static List<CellCoord>? Detour(WorldState world, Closed closed, CellCoord from, CellCoord to, bool openOnly)
    {
        if (world.Map.Geology is { HasSea: true } g && !g.IsDeepSea(from) && !g.SameShore(from, to)) return null; // a ilha: nem procura
        // a caixa cresce até conter o chão de mina que a reta corta: dois montes vizinhos também se contornam
        for (int slack = Slack; slack <= 2 * Math.Max(world.Map.Width, world.Map.Height); slack *= 2)
        {
            int x0 = Math.Min(from.X, to.X) - slack, y0 = Math.Min(from.Y, to.Y) - slack, x1 = Math.Max(from.X, to.X) + slack, y1 = Math.Max(from.Y, to.Y) + slack;
            var back = new Dictionary<CellCoord, CellCoord> { [from] = from };
            var open = new Queue<CellCoord>([from]);
            while (open.TryDequeue(out var at))
            {
                if (at == to)
                {
                    var way = new List<CellCoord> { at };
                    while (at != from) way.Add(at = back[at]);
                    way.Reverse();
                    return way;
                }
                foreach (var (dx, dy) in Sides)
                {
                    var next = new CellCoord(at.X + dx, at.Y + dy);
                    if (next.X < x0 || next.Y < y0 || next.X > x1 || next.Y > y1 || back.ContainsKey(next)) continue;
                    if (next != to && (closed.Keeps(next) || !(openOnly ? Open(world, next) : world.Map.TryGetCell(next, out _)))) continue;
                    back[next] = at;
                    open.Enqueue(next);
                }
            }
        }
        return null;
    }
}
