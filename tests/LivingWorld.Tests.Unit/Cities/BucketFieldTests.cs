using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#197: a distância pela rede com a fila em degraus é a do heap até o último algarismo, e o caminho lido dela é o que o heap
/// guardava: a velocidade muda, o mundo não.</summary>
public class BucketFieldTests
{
    [Fact]
    public void Every_distance_of_a_village_network_is_the_one_of_the_heap()
    {
        var (world, clock) = ScenarioRunner.Create(4);
        clock.Run(world, world.Calendar.HoursPerMonth + 1);
        var state = StreetRoutes.StateOf(world);
        var byHeap = new double[state.NetCount];
        var byBucket = new double[state.NetCount];

        for (int k = 0; k < 40; k++)
        {
            int root = (int)(k * 7919L % state.NetCount);
            StreetRoutes.HeapField(state, state.NetCell[root], byHeap);
            Assert.True(state.Buckets.FromRoot(state.AdjStart, state.AdjNode, state.AdjCost, state.NetCount, root, state.CheapestPass, state.DearestPass, byBucket));
            Assert.Equal(byHeap, byBucket);
        }
    }

    [Theory]
    [InlineData(1, 1.0)] // chão de passo igual: muitos caminhos empatados
    [InlineData(4, 1.0)]
    [InlineData(9, 40.0)] // passagens de custos bem diferentes
    public void Distance_and_path_match_the_heap_on_a_drawn_grid(int seed, double spread)
    {
        const int Side = 48;
        var (start, node, cost, cheapest, dearest) = Grid(Side, seed, spread);
        var field = new BucketField();
        var dist = new double[Side * Side];
        foreach (int root in new[] { 0, Side * Side / 2 + 7, Side * Side - 1 })
        {
            var (expected, previous) = Heap(start, node, cost, root);
            Assert.True(field.FromRoot(start, node, cost, dist.Length, root, cheapest, dearest, dist));
            Assert.Equal(expected, dist);
            for (int i = 0; i < dist.Length; i++)
                Assert.Equal(previous[i], double.IsPositiveInfinity(dist[i]) ? -1 : BucketField.Previous(start, node, cost, dist, i));
        }
    }

    /// <summary>A entrada da rede de cada célula do mapa (e a distância até ela) é a do heap, na vila de verdade.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(42)]
    public void Every_entry_of_a_village_map_is_the_one_of_the_heap(int seed)
    {
        var (world, clock) = ScenarioRunner.Create((ulong)seed);
        clock.Run(world, world.Calendar.HoursPerMonth + 1);
        AssertEntries(StreetRoutes.StateOf(world));
    }

    /// <summary>O mesmo numa grade em que quase tudo empata (chão e passo iguais) e em outra de custos sorteados.</summary>
    [Theory]
    [InlineData(1, 1.0, 0.0)]
    [InlineData(4, 1.0, 0.0)]
    [InlineData(9, 40.0, 0.0)]
    [InlineData(4, 1.0, 0.2)]
    [InlineData(9, 40.0, 0.2)]
    public void Every_entry_matches_the_heap_on_a_drawn_map(int seed, double spread, double fenced)
    {
        const int Side = 60;
        const int Cells = Side * Side;
        double Draw(int i) { uint h = (uint)(i * 2654435761u + (uint)seed * 40503u); h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return h % 1000 / 1000.0; }
        var state = new StreetRouteState
        {
            W = Side,
            H = Side,
            Base = 0.013,
            AnyNet = true,
            Net = [.. Enumerable.Range(0, Cells).Select(i => Draw(i + Cells) < 0.02)],
            Terrain = [.. Enumerable.Range(0, Cells).Select(i => 1 + (spread - 1) * Math.Floor(Draw(i) * 5) / 5)],
            Factor = [.. Enumerable.Repeat(1.0, Cells)],
            Kind = [.. Enumerable.Range(0, Cells).Select(i => Draw(i + Cells) >= 0.02 && Draw(i + 2 * Cells) < fenced ? StreetRoutes.Fenced : (byte)0)], // #674: sem quintal e com um quinto do mapa cercado
            G = new double[Cells],
            Entry = new int[Cells],
        };
        if (fenced > 0) state.YardOwner[0] = 1; // há quintal no mapa
        AssertEntries(state);
    }

    private static void AssertEntries(StreetRouteState state)
    {
        Assert.Contains(true, state.Net);
        StreetRoutes.HeapEntries(state);
        double[] dist = [.. state.G];
        int[] entry = [.. state.Entry];
        Array.Fill(state.G, -1);
        Array.Fill(state.Entry, -7);
        Assert.True(StreetRoutes.BucketEntries(state));
        Assert.Equal(dist, state.G);
        Assert.Equal(entry, state.Entry);
        Assert.True(entry.Distinct().Count() > 1); // mais de uma entrada: há o que desempatar
    }

    /// <summary>O anterior fica lembrado depois da primeira vez; o campo que volta do estoque para outro polo esquece os do polo velho.</summary>
    [Fact]
    public void A_field_reused_for_another_hub_forgets_the_steps_of_the_old_one()
    {
        var (world, clock) = ScenarioRunner.Create(4);
        clock.Run(world, world.Calendar.HoursPerMonth + 1);
        var state = StreetRoutes.StateOf(world);
        var field = new RouteField(state.NetCount);
        foreach (int root in new[] { 0, state.NetCount / 2 })
        {
            StreetRoutes.HeapField(state, state.NetCell[root], field.Dist);
            field.Reuse();
            for (int again = 0; again < 2; again++)
                for (int i = 0; i < state.NetCount; i++)
                    if (!double.IsPositiveInfinity(field.Dist[i]))
                        Assert.Equal(BucketField.Previous(state.AdjStart, state.AdjNode, state.AdjCost, field.Dist, i), field.Previous(state, i));
        }
    }

    [Fact]
    public void A_free_pass_or_one_thousands_of_times_dearer_is_left_to_the_heap()
    {
        int[] start = [0, 1, 2], node = [1, 0];
        double[] cost = [1.0, 1.0], dist = new double[2];
        var field = new BucketField();
        Assert.False(field.FromRoot(start, node, cost, 2, 0, cheapest: 0, dearest: 1, dist));
        Assert.False(field.FromRoot(start, node, cost, 2, 0, cheapest: 1, dearest: BucketField.MaxBuckets, dist));
        Assert.True(field.FromRoot(start, node, cost, 2, 0, cheapest: 1, dearest: 1, dist));
        Assert.Equal([0.0, 1.0], dist);
    }

    /// <summary>Grade de oito vizinhos com buracos; os custos saem de uma conta fixa da semente.</summary>
    private static (int[] Start, int[] Node, double[] Cost, double Cheapest, double Dearest) Grid(int side, int seed, double spread)
    {
        int n = side * side;
        double Draw(int i) { uint h = (uint)(i * 2654435761u + (uint)seed * 40503u); h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return h % 1000 / 1000.0; }
        bool Open(int i) => i is 0 || i == n - 1 || i == n / 2 + 7 || Draw(i + n) > 0.2;
        double Pace(int i) => 1 + (spread - 1) * Math.Floor(Draw(i) * 5) / 5;
        var start = new int[n + 1];
        var node = new List<int>();
        var cost = new List<double>();
        for (int i = 0; i < n; i++)
        {
            start[i] = node.Count;
            if (!Open(i)) continue;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = i % side + dx, y = i / side + dy, m = y * side + x;
                    if ((dx == 0 && dy == 0) || x < 0 || y < 0 || x >= side || y >= side || !Open(m)) continue;
                    node.Add(m);
                    cost.Add(0.013 * (dx != 0 && dy != 0 ? Math.Sqrt(2) : 1) * (Pace(i) + Pace(m)) / 2.0);
                }
        }
        start[n] = node.Count;
        return (start, [.. node], [.. cost], cost.Min(), cost.Max());
    }

    private static (double[] Dist, int[] Previous) Heap(int[] start, int[] node, double[] cost, int root)
    {
        var dist = Enumerable.Repeat(double.PositiveInfinity, start.Length - 1).ToArray();
        var previous = Enumerable.Repeat(-1, dist.Length).ToArray();
        var queue = new PriorityQueue<int, (double, int)>();
        dist[root] = 0;
        queue.Enqueue(root, (0, root));
        while (queue.TryDequeue(out int at, out var key))
        {
            if (key.Item1 > dist[at]) continue;
            for (int j = start[at]; j < start[at + 1]; j++)
            {
                double c = key.Item1 + cost[j];
                if (c >= dist[node[j]]) continue;
                dist[node[j]] = c;
                previous[node[j]] = at;
                queue.Enqueue(node[j], (c, node[j]));
            }
        }
        return (dist, previous);
    }
}
