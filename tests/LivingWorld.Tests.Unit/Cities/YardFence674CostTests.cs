using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#674 (AD-428): a volta em torno do quintal custa o que é andado (o vau inclusive), a pergunta "é longe?" não a procura e o que se guarda dela
/// tem teto de memória.</summary>
public class YardFence674CostTests
{
    private static List<CellCoord> Points(WorldState world, int homes) =>
        [.. world.Households.Where(h => !h.IsHomeless).Select(h => h.Location).Distinct().Take(homes), .. world.Workplaces.Select(w => w.Location).Distinct().Take(20)];

    [Fact]
    public void The_ceiling_answers_across_yards_without_looking_for_the_way_around()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var points = Points(world, 60);
        var state = StreetRoutes.StateOf(world);
        world.RouteState!.Pairs.Clear();
        StreetRoutes.ClearBends(state);
        long made = state.BendsMade, computed = state.Computed;
        var ceilings = new List<(CellCoord From, CellCoord To, double? Ceiling)>();
        foreach (var from in points) foreach (var to in points) if (from != to) ceilings.Add((from, to, StreetRoutes.CostCeiling(world, from, to)));
        Assert.Equal((made, computed), (state.BendsMade, state.Computed));

        int answered = 0, bent = 0;
        foreach (var (from, to, ceiling) in ceilings)
        {
            var route = StreetRoutes.Get(world, from, to);
            if (ceiling is { } c)
            {
                answered++;
                Assert.True(c >= route.Cost + route.Water * state.FordPerCell, $"{from}→{to}: teto {c} < {route.Cost}");
            }
        }
        bent = state.Bends.Count;
        Assert.True(bent > 50 && answered > ceilings.Count / 2, $"respondidas {answered} de {ceilings.Count}, voltas {bent}");
    }

    /// <summary>#1338: quem sai pela mesma quina para lugares diferentes cruza o mesmo quintal entre as mesmas duas células: o trecho se procura uma vez, e
    /// a rota é a de quem procura de novo a cada volta.</summary>
    [Fact]
    public void A_stretch_around_a_yard_is_searched_once_and_the_ways_stay_the_same()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var (forgetful, _) = MenuWorlds.Load("cidade-media", 4242);
        var (state, other) = (StreetRoutes.StateOf(world), StreetRoutes.StateOf(forgetful));
        StreetRoutes.ClearBends(state);
        long before = state.SkirtsMade, forgotten = other.SkirtsMade;
        var points = Points(world, 60);
        foreach (var from in points)
            foreach (var to in points)
            {
                if (from == to) continue;
                StreetRoutes.ClearBends(other);
                Assert.Equal(StreetRoutes.CostOf(forgetful, from, to), StreetRoutes.CostOf(world, from, to));
                Assert.Equal(StreetRoutes.PathOf(forgetful, from, to), StreetRoutes.PathOf(world, from, to));
            }
        Assert.Equal(state.Skirts.Count, state.SkirtsMade - before);
        Assert.True(state.SkirtsMade - before < (other.SkirtsMade - forgotten) / 2, $"buscas {state.SkirtsMade - before} e {other.SkirtsMade - forgotten}");
    }

    [Fact]
    public void What_is_kept_of_the_ways_around_never_passes_its_memory_limit_and_a_full_store_changes_no_route()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var (tight, _) = MenuWorlds.Load("cidade-media", 4242);
        var small = StreetRoutes.StateOf(tight);
        small.BendLimit = 2_000;
        int emptied = 0, before = 0;
        var points = Points(world, 40);
        foreach (var from in points)
            foreach (var to in points)
            {
                if (from == to) continue;
                Assert.Equal(StreetRoutes.CostOf(world, from, to), StreetRoutes.CostOf(tight, from, to));
                Assert.Equal(StreetRoutes.PathOf(world, from, to), StreetRoutes.PathOf(tight, from, to));
                Assert.InRange(small.BendSize, small.Bends.Values.Sum(b => b.Steps.Length / 4), small.BendLimit);
                if (small.Bends.Count < before) emptied++;
                before = small.Bends.Count;
            }
        Assert.True(emptied > 3, $"esvaziado {emptied}");
        Assert.Equal(StreetRoutes.MaxBendSize, StreetRoutes.StateOf(world).BendLimit);
    }

    /// <summary>Um rio encosta nos dois lados do quintal: a reta passa a seco por dentro da cerca, a volta tem de vadear. Quem anda paga o vau da volta.</summary>
    [Fact]
    public void Going_around_a_yard_through_a_river_pays_for_the_ford()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var state = StreetRoutes.StateOf(world);
        Assert.True(state.FordPerCell > 0);
        var yards = YardStats.Of(world).Yards;
        int forded = 0;
        foreach (var (yard, owner) in yards.OrderBy(y => (y.Key.Y, y.Key.X)))
        {
            CellCoord west = yard, east = yard;
            while (yards.GetValueOrDefault(west, -1) == owner) west = new CellCoord(west.X - 1, west.Y);
            while (yards.GetValueOrDefault(east, -1) == owner) east = new CellCoord(east.X + 1, east.Y);
            if (!Free(west) || !Free(east) || yard.X != west.X + 1 || east.X - west.X < 3) continue;
            // o rio: a coluna do meio do quintal, de ponta a ponta do mapa, menos onde há quintal ou prédio
            int column = (west.X + east.X) / 2;
            var river = Enumerable.Range(0, state.H).Select(y => y * state.W + column).Where(i => state.Kind[i] == 0 && !state.Wade[i]).ToList();
            foreach (int i in river) state.Wade[i] = true;
            Forget();
            double? ceiling = StreetRoutes.CostCeiling(world, west, east);
            var route = StreetRoutes.Get(world, west, east);
            var path = StreetRoutes.PathOf(world, west, east);
            int wet = path.Count(c => state.Wade[c.Y * state.W + c.X]);
            bool around = route.E < 0 && !path.Any(yards.ContainsKey);
            if (around && wet > 0)
            {
                forded++;
                Assert.Equal(wet, route.Water);
                Assert.True((StreetRoutes.CostCeiling(world, west, east) ?? double.MaxValue) >= route.Cost + route.Water * state.FordPerCell);
                if (ceiling is { } c) Assert.True(c >= route.Cost + route.Water * state.FordPerCell);
            }
            foreach (int i in river) state.Wade[i] = false;
            Forget();
            if (forded == 5) break;
        }
        Assert.True(forded == 5, $"voltas pelo rio {forded}");

        bool Free(CellCoord c) => world.Map.TryGetCell(c, out _) && state.Kind[c.Y * state.W + c.X] == 0;
        void Forget() { state.Pairs.Clear(); StreetRoutes.ClearBends(state); state.Legs.Clear(); }
    }
}
