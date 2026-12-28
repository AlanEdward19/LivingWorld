namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#197: distância de uma ou de várias fontes a todas as células, com a fila em degraus (Dial) no lugar do heap. O degrau não
/// passa da passagem mais barata, então quem sai de um degrau já tem a distância final, e pôr ou tirar da fila custa uma conta em vez
/// de uma descida no heap. A distância é a mesma do heap até o último algarismo: nos dois é a menor soma, passo a passo, entre todos
/// os caminhos. O anterior de cada célula não sai daqui: é o vizinho que a fecha, no empate o de menor distância e depois o de menor
/// índice (o primeiro que sairia do heap).</summary>
internal sealed class BucketField
{
    /// <summary>Acima disto (passagem mais cara ÷ mais barata) os degraus não compensam: quem chama usa o heap.</summary>
    internal const int MaxBuckets = 1 << 14;

    private int[] _head = [];
    private int[] _node = new int[256], _next = new int[256];
    private int _used;
    private double _perBucket;
    private int _mask;

    /// <summary>Prepara a fila para passagens de <paramref name="cheapest"/> a <paramref name="dearest"/>; falso se a razão não cabe.</summary>
    private bool Begin(double cheapest, double dearest)
    {
        if (!(cheapest > 0) || !(dearest / cheapest < MaxBuckets / 2)) return false;
        _perBucket = (1 + 1e-9) / cheapest; // o degrau um fio mais fino que a passagem mais barata: o arredondamento não junta duas
        int need = (int)(dearest * _perBucket) + 3, size = 4;
        while (size < need) size *= 2;
        if (_head.Length < size) { _head = new int[size]; Array.Fill(_head, -1); }
        _mask = _head.Length - 1;
        _used = 0;
        return true;
    }

    private void Put(int node, long bucket)
    {
        if (_used == _node.Length) { Array.Resize(ref _node, _used * 2); Array.Resize(ref _next, _used * 2); }
        ref int head = ref _head[(int)(bucket & _mask)];
        _node[_used] = node;
        _next[_used] = head;
        head = _used++;
    }

    /// <summary>A distância de <paramref name="root"/> a cada nó da rede em lista de vizinhos (∞ onde não chega).</summary>
    public bool FromRoot(int[] adjStart, int[] adjNode, double[] adjCost, int count, int root, double cheapest, double dearest, double[] dist)
    {
        if (!Begin(cheapest, dearest)) return false;
        Array.Fill(dist, double.PositiveInfinity, 0, count);
        double per = _perBucket;
        dist[root] = 0;
        Put(root, 0);
        int waiting = 1;
        for (long bucket = 0; waiting > 0; bucket++)
        {
            int at = _head[(int)(bucket & _mask)];
            if (at < 0) continue;
            _head[(int)(bucket & _mask)] = -1;
            for (; at >= 0; at = _next[at])
            {
                waiting--;
                int node = _node[at];
                double d = dist[node];
                if ((long)(d * per) != bucket) continue; // entrada velha: já saiu por uma distância menor
                for (int j = adjStart[node], end = adjStart[node + 1]; j < end; j++)
                {
                    int m = adjNode[j];
                    double c = d + adjCost[j];
                    if (c >= dist[m]) continue;
                    dist[m] = c;
                    Put(m, (long)(c * per));
                    waiting++;
                }
            }
        }
        return true;
    }

    /// <summary>O anterior de <paramref name="node"/> no campo de distância <paramref name="dist"/> (−1 na raiz): o vizinho que fecha a
    /// conta, no empate o de menor distância e depois o de menor índice.</summary>
    public static int Previous(int[] adjStart, int[] adjNode, double[] adjCost, double[] dist, int node)
    {
        double d = dist[node];
        if (d == 0) return -1;
        int best = -1;
        for (int j = adjStart[node], end = adjStart[node + 1]; j < end; j++)
        {
            int m = adjNode[j];
            double dm = dist[m];
            if (dm + adjCost[j] != d) continue;
            if (best < 0 || dm < dist[best] || (dm == dist[best] && m < best)) best = m;
        }
        return best;
    }

    /// <summary>De cada célula da grade, a fonte mais perto (<paramref name="entry"/>) e a distância até ela. A passagem entre duas
    /// vizinhas custa <paramref name="unit"/> × comprimento × média do terreno × média do passo. Não se entra na célula de tipo <paramref name="closed"/> (#674: o quintal cercado).</summary>
    public bool FromSources(bool[] sources, int w, int h, double unit, double[] terrain, double[] factor, (int Dx, int Dy, double Len)[] steps, double[] dist, int[] entry, byte[]? kind = null, byte closed = 0)
    {
        double lowT = double.PositiveInfinity, highT = 0, lowF = double.PositiveInfinity, highF = 0;
        int n = w * h;
        for (int i = 0; i < n; i++)
        {
            double t = terrain[i], f = factor[i];
            if (t < lowT) lowT = t;
            if (t > highT) highT = t;
            if (f < lowF) lowF = f;
            if (f > highF) highF = f;
        }
        if (!Begin(unit * lowT * lowF, unit * Math.Sqrt(2) * highT * highF)) return false;
        double per = _perBucket;
        int waiting = 0;
        for (int i = 0; i < n; i++)
        {
            if (sources[i]) { dist[i] = 0; entry[i] = i; Put(i, 0); waiting++; }
            else { dist[i] = double.PositiveInfinity; entry[i] = -1; }
        }
        for (long bucket = 0; waiting > 0; bucket++)
        {
            int at = _head[(int)(bucket & _mask)];
            if (at < 0) continue;
            _head[(int)(bucket & _mask)] = -1;
            for (; at >= 0; at = _next[at])
            {
                waiting--;
                int cell = _node[at];
                double d = dist[cell];
                if ((long)(d * per) != bucket) continue;
                int x = cell % w, y = cell / w, from = -1;
                double tAt = terrain[cell], fAt = factor[cell], fromD = 0;
                for (int k = 0; k < steps.Length; k++)
                {
                    var (dx, dy, len) = steps[k];
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int m = ny * w + nx;
                    if (kind is not null && kind[m] == closed) continue;
                    double dm = dist[m], pass = unit * len * (tAt + terrain[m]) * 0.5 * (fAt + factor[m]) * 0.5;
                    double c = d + pass;
                    if (c < dm) { dist[m] = c; Put(m, (long)(c * per)); waiting++; }
                    else if (dm < d && dm + pass == d && (from < 0 || dm < fromD || (dm == fromD && m < from))) { from = m; fromD = dm; }
                }
                if (from >= 0) entry[cell] = entry[from];
            }
        }
        return true;
    }
}
