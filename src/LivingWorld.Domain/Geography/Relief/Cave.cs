namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: uma gruta por dentro: a boca, a célula livre em frente dela encosta abaixo (por onde se entra) e os lugares de dormir da
/// galeria. Cada lugar é de uma pessoa: a 3 m do vizinho, com pedra afastada nas duas pontas do corpo deitado, e longe da boca o bastante
/// para a passagem ficar livre. A lotação é o que a galeria comporta. Função pura da geologia.</summary>
public sealed class Cave
{
    /// <summary>Do primeiro ao último passo da boca em que se dorme (células), a distância entre dois lugares e o recuo de quem entra.</summary>
    private const int NearSteps = 2, FarSteps = 16, BedGap = 2, FrontCells = 2;

    private static readonly (int Dx, int Dy)[] Sides = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private static readonly (int Dx, int Dy)[] Around = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];

    public required CellCoord Mouth { get; init; }

    /// <summary>A célula de fora, em frente à boca: quem entra ou sai passa por ela.</summary>
    public required CellCoord Front { get; init; }

    /// <summary>Os lugares, do mais perto da boca ao mais fundo.</summary>
    public required CellCoord[] Beds { get; init; }

    /// <summary>Por lugar, o caminho dentro da galeria: da boca ao lugar, pontas inclusive.</summary>
    public required CellCoord[][] Ways { get; init; }

    internal static Cave Of(MapGeology g, CellCoord mouth)
    {
        var from = new Dictionary<CellCoord, CellCoord>();
        var steps = new Dictionary<CellCoord, int> { [mouth] = 0 };
        var open = new Queue<CellCoord>([mouth]);
        var beds = new List<CellCoord>();
        while (open.TryDequeue(out var at))
        {
            int step = steps[at];
            if (step >= NearSteps && FitsABody(g, at) && beds.All(b => Math.Max(Math.Abs(b.X - at.X), Math.Abs(b.Y - at.Y)) >= BedGap)) beds.Add(at);
            if (step == FarSteps) continue;
            foreach (var (dx, dy) in Sides)
            {
                var next = new CellCoord(at.X + dx, at.Y + dy);
                if (g.CaveAt(next) is null || !steps.TryAdd(next, step + 1)) continue;
                from[next] = at;
                open.Enqueue(next);
            }
        }
        return new Cave { Mouth = mouth, Front = FrontOf(g, mouth), Beds = [.. beds], Ways = beds.Select(b => WayTo(b, from)).ToArray() };
    }

    /// <summary>O corpo deitado (mais comprido que a célula) cabe: a galeria segue dos dois lados, num rumo ou no outro.</summary>
    private static bool FitsABody(MapGeology g, CellCoord c) =>
        g.CaveAt(new(c.X - 1, c.Y)) is not null && g.CaveAt(new(c.X + 1, c.Y)) is not null
        || g.CaveAt(new(c.X, c.Y - 1)) is not null && g.CaveAt(new(c.X, c.Y + 1)) is not null;

    private static CellCoord[] WayTo(CellCoord bed, Dictionary<CellCoord, CellCoord> from)
    {
        var way = new List<CellCoord> { bed };
        while (from.TryGetValue(way[^1], out var back)) way.Add(back);
        way.Reverse();
        return [.. way];
    }

    /// <summary>A mais baixa das células secas a dois passos da boca: a boca abre encosta abaixo.</summary>
    private static CellCoord FrontOf(MapGeology g, CellCoord mouth)
    {
        var best = mouth;
        double low = double.MaxValue;
        foreach (var (dx, dy) in Around)
        {
            var cell = new CellCoord(mouth.X + dx * FrontCells, mouth.Y + dy * FrontCells);
            if (g.IndexOf(cell) < 0 || g.IsWater(cell) || g.HeightM(cell) >= low) continue;
            best = cell;
            low = g.HeightM(cell);
        }
        return best;
    }
}
