namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#308 (ADR-0072): a rota fora do caminho num mapa de relevo contínuo. A reta paga cada subida do meio (não só o desnível entre
/// as pontas) e, quando há morro no meio, procura-se a trilha que o contorna ou passa pela garganta. O relevo não muda, então a trilha
/// achada vale para sempre; sem relevo contínuo nada disto roda.</summary>
internal static class HillTrail
{
    /// <summary>Passo da grade da busca e da amostra da subida, em células: menor que isso a altura é a mesma encosta.</summary>
    internal const int Step = 4;

    /// <summary>Subida no meio da reta (m, além do desnível) a partir da qual vale procurar outro caminho.</summary>
    internal const double WorthClimbM = 1.5;

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    /// <summary>Metros subidos na reta de <paramref name="a"/> a <paramref name="b"/> além do desnível entre as pontas (sobe e desce no
    /// meio), e as células d'água do meio.</summary>
    internal static (double ExtraM, int Water) Along(StreetRouteState state, int a, int b)
    {
        int ax = a % state.W, ay = a / state.W, bx = b % state.W, by = b / state.W;
        int dx = Math.Abs(bx - ax), dy = Math.Abs(by - ay), sx = bx > ax ? 1 : -1, sy = by > ay ? 1 : -1;
        int x = ax, y = ay, steps = dx + dy, error = dx - dy, water = 0;
        dx *= 2; dy *= 2;
        double up = 0;
        float last = state.Alt[a];
        for (int i = 1; i < steps; i++)
        {
            if (error > 0) { x += sx; error -= dy; }
            else { y += sy; error += dx; }
            int c = y * state.W + x;
            if (state.Water[c]) water++;
            if (i % Step != 0) continue;
            float here = state.Alt[c];
            if (here > last) up += here - last;
            last = here;
        }
        up += Math.Max(0, state.Alt[b] - last);
        return (Math.Max(0, up - Math.Max(0, state.Alt[b] - state.Alt[a])), water);
    }

    /// <summary>Há morro no meio da reta: outro caminho pode custar menos.</summary>
    internal static bool Worth(StreetRouteState state, int a, int b) => state.Relief && Along(state, a, b).ExtraM > WorthClimbM;

    /// <summary>Os pontos da trilha mais barata entre as duas células (pontas inclusive), por uma busca na grade larga: distância e terreno,
    /// a subida de cada lance e o vau. Nulo quando ela é a própria reta.</summary>
    internal static int[]? Find(StreetRouteState state, int a, int b)
    {
        long key = ((long)a << 32) | (uint)b;
        if (state.TrailsFord != state.FordPerCell) { state.Trails.Clear(); state.TrailsFord = state.FordPerCell; }
        if (state.Trails.TryGetValue(key, out var known)) return known;
        if (state.Trails.Count >= MaxKept) state.Trails.Clear(); // função pura do mapa: pedida de novo, sai igual
        return state.Trails[key] = Search(state, a, b);
    }

    private const int MaxKept = 20_000;

    /// <summary>#1221: a quantos metros de chão plano equivale, para quem leva carga, um metro subido e um descido (o freio). A carroça que rola a 3%
    /// troca 1 m de subida por uns 30; o jumento carregado, por uns 18. Só escolhe por onde procurar: quem decide é o tempo da ida.</summary>
    private const double LadenUp = 18, LadenDown = 9;

    internal static double LadenHours(double up, double down) => (LadenUp * up + LadenDown * down) / (Domain.Geography.WorldScale.ReferenceWalkMps * 3600);

    /// <summary>#1221: a trilha de quem leva carga: mais longa e menos íngreme que a de quem anda. Guardada como a outra (função pura do mapa).</summary>
    internal static int[]? FindGentle(StreetRouteState state, int a, int b)
    {
        long key = ((long)a << 32) | (uint)b;
        if (state.GentleFord != state.FordPerCell) { state.Gentle.Clear(); state.GentleFord = state.FordPerCell; }
        if (state.Gentle.TryGetValue(key, out var known)) return known;
        if (state.Gentle.Count >= MaxKept) state.Gentle.Clear();
        return state.Gentle[key] = Search(state, a, b, laden: true);
    }

    private static int[]? Search(StreetRouteState state, int a, int b, bool laden = false)
    {
        int w = (state.W - 1) / Step + 1, h = (state.H - 1) / Step + 1, n = w * h;
        if (state.TrailG.Length != n) { state.TrailG = new double[n]; state.TrailPrev = new int[n]; state.TrailSeen = new int[n]; state.TrailStamp = 0; }
        int stamp = ++state.TrailStamp;
        if (stamp == int.MaxValue) { Array.Clear(state.TrailSeen); state.TrailStamp = stamp = 1; }
        var g = state.TrailG; var prev = state.TrailPrev; var seen = state.TrailSeen;
        int start = Node(state, a, w, h), goal = Node(state, b, w, h);
        if (start == goal) return null;
        int gx = goal % w, gy = goal / w;
        double unit = state.Base * state.MinTerrain * Step;
        float goalAlt = state.Alt[CellOf(state, goal, w)];
        var queue = state.Queue;
        queue.Clear();
        seen[start] = stamp; g[start] = 0; prev[start] = -1;
        queue.Enqueue(start, (Floor(start), start));
        while (queue.TryDequeue(out int at, out var priority))
        {
            if (at == goal) break;
            if (priority.Item1 > g[at] + Floor(at) + 1e-12) continue; // entrada velha
            int ax = at % w, ay = at / w, from = CellOf(state, at, w);
            foreach (var (dx, dy) in Sides)
            {
                int nx = ax + dx, ny = ay + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int next = ny * w + nx;
                double cost = g[at] + Cost(state, from, CellOf(state, next, w), laden);
                if (seen[next] == stamp && cost >= g[next]) continue;
                seen[next] = stamp; g[next] = cost; prev[next] = at;
                queue.Enqueue(next, (cost + Floor(next), next));
            }
        }
        var points = new List<int> { b };
        for (int c = prev[goal]; c >= 0 && c != start; c = prev[c]) points.Add(CellOf(state, c, w));
        points.Add(a);
        points.Reverse();
        var straight = Straighten(state, points, laden);
        return straight.Length == 2 ? null : straight;

        double Floor(int c)
        {
            int ddx = Math.Abs(c % w - gx), ddy = Math.Abs(c / w - gy);
            return unit * (Math.Max(ddx, ddy) + 0.41421356237309515 * Math.Min(ddx, ddy)) * (1 - 1e-9)
                + Math.Max(0, goalAlt - state.Alt[CellOf(state, c, w)]) * state.AltWeight * (1 - 1e-9);
        }
    }

    /// <summary>Tira os cotovelos da grade: pula para o ponto mais longe (até oito à frente) cuja reta não custa mais que os lances.</summary>
    private static int[] Straighten(StreetRouteState state, List<int> points, bool laden)
    {
        var kept = new List<int> { points[0] };
        for (int i = 0; i < points.Count - 1;)
        {
            int best = i + 1;
            double run = Cost(state, points[i], points[i + 1], laden);
            for (int j = i + 2; j < points.Count && j <= i + 8; j++)
            {
                run += Cost(state, points[j - 1], points[j], laden);
                if (Cost(state, points[i], points[j], laden) <= run * (1 + 1e-9)) best = j;
            }
            kept.Add(points[best]);
            i = best;
        }
        return [.. kept];
    }

    /// <summary>Custo de um lance só pelo que não muda (terreno das pontas, distância, subida, vau): a trilha não depende de quando foi pedida.</summary>
    private static double Cost(StreetRouteState state, int a, int b, bool laden)
    {
        double dx = b % state.W - a % state.W, dy = b / state.W - a / state.W;
        var (extra, water) = Along(state, a, b);
        double up = Math.Max(0, state.Alt[b] - state.Alt[a]) + extra;
        return state.Base * Math.Sqrt(dx * dx + dy * dy) * (state.Terrain[a] + state.Terrain[b]) / 2.0
            + up * state.AltWeight + (laden ? LadenHours(up, up - (state.Alt[b] - state.Alt[a])) : 0)
            + (water + (state.Water[b] ? 1 : 0)) * Math.Max(state.FordPerCell, state.Base);
    }

    private static int Node(StreetRouteState state, int cell, int w, int h) =>
        Math.Min(h - 1, (cell / state.W + Step / 2) / Step) * w + Math.Min(w - 1, (cell % state.W + Step / 2) / Step);

    private static int CellOf(StreetRouteState state, int node, int w) => node / w * Step * state.W + node % w * Step;
}
