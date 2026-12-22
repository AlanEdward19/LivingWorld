using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#660 (AD-418): quem anda a pé anda no passo de gente. A rota desenhada (e a pose de quem viaja) é a reta que o motor cronometra,
/// com passo em diagonal, não a escada de passos retos (até √2 mais longa no mesmo tempo: 1,6–2,5 m/s na tela). Cada teste nomeia o
/// controle que o faria falhar.</summary>
public class WalkPace660Tests
{
    /// <summary>Uma ponta de onde a reta até (+dx, +dy) e a faixa de uma célula em volta dela são secas (sem vau que desvie a rota).</summary>
    private static CellCoord DryStart(WorldState world, int dx, int dy)
    {
        bool Near(int x, int y)
        {
            double t = Math.Clamp((double)(x * dx + y * dy) / (dx * dx + dy * dy), 0, 1);
            double ex = x - t * dx, ey = y - t * dy;
            return ex * ex + ey * ey <= 2.0;
        }
        for (int y = 2; y + dy + 3 < world.Map.Height; y++)
            for (int x = 2; x + dx + 3 < world.Map.Width; x++)
            {
                bool dry = true;
                for (int oy = -1; oy <= dy + 1 && dry; oy++)
                    for (int ox = -1; ox <= dx + 1 && dry; ox++)
                        dry = !Near(ox, oy) || !world.Map.CellAt(new CellCoord(x + ox, y + oy)).HasWater;
                if (dry) return new CellCoord(x, y);
            }
        throw new InvalidOperationException($"mapa sem reta seca de ({dx},{dy})");
    }

    private static double Length(IReadOnlyList<CellCoord> path)
    {
        double total = 0;
        for (int i = 1; i < path.Count; i++)
        {
            int dx = path[i].X - path[i - 1].X, dy = path[i].Y - path[i - 1].Y;
            Assert.True(Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1, $"a rota anda de vizinha em vizinha: {path[i - 1]} → {path[i]}");
            total += Math.Sqrt(dx * dx + dy * dy);
        }
        return total;
    }

    /// <summary>Controle: a escada de 4 vizinhos (a rasterização de antes) desenha 16 passos retos (24 m) na diagonal de 8×8 que o motor
    /// cronometra como 11,3 células (17 m): 41% mais chão no mesmo tempo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_drawn_route_across_open_ground_is_as_long_as_the_straight_line_it_is_timed_by(bool streets)
    {
        var world = ScenarioRunner.Create(3, initialPopulation: 300,
            cityLayout: LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = new LivingWorld.Domain.Cities.StreetRules(Enabled: streets) }).World;
        if (world.Ground is { } ground) ground.ObstacleTick = long.MinValue;
        foreach (var (dx, dy) in new[] { (8, 8), (8, 3), (2, 7) })
        {
            var a = DryStart(world, dx, dy);
            var b = new CellCoord(a.X + dx, a.Y + dy);
            var path = StreetRoutes.PathOf(world, a, b);
            Assert.Equal(a, path[0]);
            Assert.Equal(b, path[^1]);
            double straight = Math.Sqrt(dx * dx + dy * dy);
            Assert.True(Length(path) <= straight * 1.09, $"({dx},{dy}) com ruas={streets}: a rota desenhada tem {Length(path):F2} células para a reta de {straight:F2}");
        }
    }
}
