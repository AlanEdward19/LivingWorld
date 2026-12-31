using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#674 com a #308 e o vau: quem rodeia um quintal escolhe o lado também pelo chão. O mesmo quintal, com o lado mais curto virado morro ou córrego:
/// a volta passa a ir pelo outro lado, onde há outro lado.</summary>
public class YardDetourGround674Tests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_way_around_a_yard_avoids_the_hill_and_the_ford_when_there_is_another_side(bool hill)
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        world.RouteCacheOff = true;
        var state = StreetRoutes.StateOf(world);
        state.AnyNet = false; // só a volta no quintal: a ida pela rede de ruas tem a escolha dela
        int seen = 0, turned = 0;
        double before = 0, after = 0;
        foreach (var (from, to) in Across(state))
        {
            state.Bends.Clear();
            var flat = StreetRoutes.PathOf(world, from, to).ToList();
            // o meio da volta, longe das pontas: é ali que nasce o morro ou o córrego
            var side = flat.Where(c => Far(c, from) > 1 && Far(c, to) > 1).Select(c => c.Y * state.W + c.X).Where(c => state.Kind[c] == 0 && !state.Wade[c]).ToList();
            if (side.Count < 3) continue;
            var (relief, weight) = (state.Relief, state.AltWeight);
            float[] heights = [.. side.Select(c => state.Alt[c])];
            if (hill)
            {
                (state.Relief, state.AltWeight) = (true, state.Base * 4); // quatro passos por metro, a ordem do que a serra cobra
                foreach (int c in side) state.Alt[c] += 12;
            }
            else foreach (int c in side) state.Wade[c] = state.Water[c] = true;
            state.Bends.Clear();
            var around = StreetRoutes.PathOf(world, from, to).ToList();
            seen++;
            double cost = Worst(flat), chosen = Worst(around);
            Assert.True(chosen <= cost + 1e-6, $"{from} → {to}: {chosen} contra {cost}");
            (before, after) = (before + cost, after + chosen);
            if (chosen < cost) turned++;

            for (int i = 0; i < side.Count; i++) { state.Alt[side[i]] = heights[i]; if (!hill) state.Wade[side[i]] = state.Water[side[i]] = false; }
            (state.Relief, state.AltWeight) = (relief, weight);
        }

        Assert.True(seen >= 20 && turned > seen / 2 && after < before / 2, $"{turned} de {seen} quintais rodeados pelo outro lado; {before} → {after}");

        double Worst(List<CellCoord> path)
        {
            double sum = 0;
            for (int i = 1; i < path.Count; i++)
                sum += hill ? Math.Max(0, state.Alt[At(path[i])] - state.Alt[At(path[i - 1])]) : state.Wade[At(path[i])] ? 1 : 0;
            return sum;
        }

        int At(CellCoord c) => c.Y * state.W + c.X;
        static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    /// <summary>De um lado ao outro de cada quintal, em linha reta: as duas células de rua mais próximas.</summary>
    private static IEnumerable<(CellCoord From, CellCoord To)> Across(StreetRouteState state)
    {
        var done = new HashSet<int>();
        foreach (int cell in state.YardOwner.Keys.Order())
        {
            if (!done.Add(state.YardOwner[cell])) continue;
            foreach (int step in new[] { 1, state.W })
            {
                int a = cell, b = cell;
                while (state.Kind[a] == StreetRoutes.Fenced) a -= step;
                while (state.Kind[b] == StreetRoutes.Fenced) b += step;
                if (state.Kind[a] == 0 && state.Kind[b] == 0) yield return (new(a % state.W, a / state.W), new(b % state.W, b / state.W));
            }
        }
    }
}
