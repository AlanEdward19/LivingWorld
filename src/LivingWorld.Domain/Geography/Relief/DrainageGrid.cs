namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: a drenagem do relevo (inundação por prioridade a partir das saídas, Barnes 2014): a ordem de baixo para cima, para onde
/// cada célula escoa (a vizinha mais íngreme já alcançada) e a área que passa por ela. Toda célula chega a uma saída da borda, e a
/// superfície preenchida nunca sobe no sentido da água. Determinístico: a fila desempata pelo índice.</summary>
internal sealed class DrainageGrid
{
    private static readonly int[] Dx = [1, -1, 0, 0, 1, 1, -1, -1];
    private static readonly int[] Dy = [0, 0, 1, -1, 1, -1, 1, -1];
    private const double Diagonal = 1.4142135623730951;

    /// <summary>Caimento mínimo que a fila dá a um chão plano ou a um buraco (m por célula): a água sempre tem para onde ir.</summary>
    private const double FlatStep = 1e-3;

    public readonly int Width, Height;
    public readonly int[] Order, Receiver;
    public readonly double[] Filled, AreaM2;
    private readonly byte[] _state;
    private ulong[] _heap;
    private int _count;

    public DrainageGrid(int width, int height)
    {
        Width = width; Height = height;
        int n = width * height;
        Order = new int[n]; Receiver = new int[n]; Filled = new double[n]; AreaM2 = new double[n]; _state = new byte[n];
        _heap = new ulong[Math.Max(16, 2 * (width + height))];
    }

    /// <summary>Refaz a drenagem de <paramref name="z"/>. <paramref name="isOutlet"/>: as células da borda por onde a água sai.
    /// <paramref name="inlet"/> recebe <paramref name="inletM2"/> de bacia de fora do mapa (−1 = nenhuma).</summary>
    public void Route(double[] z, bool[] isOutlet, int inlet, double inletM2)
    {
        int n = z.Length, w = Width, h = Height, done = 0;
        Array.Clear(_state);
        _count = 0;
        for (int i = 0; i < n; i++)
        {
            if (!isOutlet[i]) continue;
            _state[i] = 1;
            Filled[i] = z[i];
            Push(Filled[i], i);
        }
        while (_count > 0)
        {
            int c = Pop();
            _state[c] = 2;
            Order[done++] = c;
            int cx = c % w, cy = c / w, best = c;
            double zc = Filled[c], steepest = 0;
            for (int k = 0; k < 8; k++)
            {
                int x = cx + Dx[k], y = cy + Dy[k];
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                int j = y * w + x;
                if (_state[j] == 0)
                {
                    _state[j] = 1;
                    Filled[j] = Math.Max(z[j], zc + FlatStep);
                    Push(Filled[j], j);
                }
                else if (_state[j] == 2 && !isOutlet[c])
                {
                    double slope = (zc - Filled[j]) / (k < 4 ? 1.0 : Diagonal);
                    if (slope > steepest) { steepest = slope; best = j; }
                }
            }
            Receiver[c] = best;
        }
        const double cell = WorldScale.CellMeters * WorldScale.CellMeters;
        Array.Fill(AreaM2, cell);
        if (inlet >= 0) AreaM2[inlet] += inletM2;
        for (int k = done - 1; k >= 0; k--)
        {
            int c = Order[k], r = Receiver[c];
            if (r != c) AreaM2[r] += AreaM2[c];
        }
    }

    // fila de prioridade em um ulong por entrada: altura em milímetros (mais um deslocamento) e o índice como desempate
    private void Push(double height, int index)
    {
        if (_count == _heap.Length) Array.Resize(ref _heap, _heap.Length * 2);
        ulong key = ((ulong)(long)((height + 100_000.0) * 1000.0) << 24) | (uint)index;
        int i = _count++;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (_heap[parent] <= key) break;
            _heap[i] = _heap[parent];
            i = parent;
        }
        _heap[i] = key;
    }

    private int Pop()
    {
        ulong top = _heap[0], last = _heap[--_count];
        int i = 0;
        while (true)
        {
            int child = 2 * i + 1;
            if (child >= _count) break;
            if (child + 1 < _count && _heap[child + 1] < _heap[child]) child++;
            if (_heap[child] >= last) break;
            _heap[i] = _heap[child];
            i = child;
        }
        _heap[i] = last;
        return (int)(top & 0xFFFFFF);
    }
}
