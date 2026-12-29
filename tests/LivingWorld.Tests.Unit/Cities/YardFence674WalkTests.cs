using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#674 com a #660: a volta no quintal e o passo de gente valem juntos. A reta livre se anda em diagonal, a que cruza quintal dá a volta também em
/// diagonal, e o trecho do quintal à porta se paga uma vez.</summary>
public class YardFence674WalkTests
{
    private static List<CellCoord> Points(WorldState world) =>
        [.. world.Households.Where(h => !h.IsHomeless).Select(h => h.Location).Distinct().Take(60), .. world.Workplaces.Select(w => w.Location).Distinct().Take(20)];

    /// <summary>O chão andado. A quina de prédio que o corpo contorna em dois passos retos (#660) conta como a diagonal que ela substitui: não é volta de quintal.</summary>
    private static double Length(StreetRouteState state, IReadOnlyList<int> cells)
    {
        int width = state.W;
        bool Slant(int a, int b) => a % width != b % width && a / width != b / width;
        double total = 0;
        for (int i = 1; i < cells.Count; i++)
        {
            if (i + 1 < cells.Count && !Slant(cells[i - 1], cells[i]) && !Slant(cells[i], cells[i + 1]) && Slant(cells[i - 1], cells[i + 1])
                && new[] { cells[i - 1], cells[i], cells[i + 1], cells[i - 1] + cells[i + 1] - cells[i] }.Any(c => state.Owner[c] != 0)) i++;
            else if (!Slant(cells[i - 1], cells[i])) { total++; continue; }
            total += Math.Sqrt(2);
        }
        return total;
    }

    private static double Straight(int a, int b, int width) => Math.Sqrt(Math.Pow(a % width - b % width, 2) + Math.Pow(a / width - b / width, 2));

    /// <summary>Controles: com a escada na reta livre o desenho sai até 41% mais longo; com o passo em diagonal também na que cruza, ele entra no quintal.</summary>
    [Fact]
    public void A_free_line_is_walked_diagonally_and_one_across_a_yard_goes_around_it()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var state = StreetRoutes.StateOf(world);
        int free = 0, around = 0;
        foreach (var from in Points(world))
            foreach (var to in Points(world))
            {
                if (from == to || StreetRoutes.Get(world, from, to) is not { Internal: false, E: < 0 } route || route.A == route.B) continue;
                var cells = StreetRoutes.PathOf(world, from, to).Select(c => c.Y * state.W + c.X).ToList();
                Assert.DoesNotContain(cells, c => state.Kind[c] == StreetRoutes.Fenced);
                long key = ((long)Math.Min(route.A, route.B) << 32) | (uint)Math.Max(route.A, route.B);
                if (state.Bends.ContainsKey(key)) { around++; continue; }
                var walk = cells[cells.IndexOf(route.A)..(cells.LastIndexOf(route.B) + 1)];
                double straight = Straight(route.A, route.B, state.W);
                if (straight < 8) continue;
                // a que só ladeia a quina de um quintal fica na escada: são poucas
                if (Length(state, walk) <= straight * 1.09) free++; else Assert.True(walk.Exists(c => BesideYard(state, c)), $"{from}→{to}");
            }
        Assert.True(free > 50 && around > 50, $"livres {free}, com volta {around}");
    }

    private static bool BesideYard(StreetRouteState state, int cell) =>
        new[] { -1, 1, -state.W, state.W }.Any(d => state.Kind[cell + d] == StreetRoutes.Fenced);

    /// <summary>Controle: com a escada nos trechos livres da volta, ela tinha mais chão que o tempo dela paga.</summary>
    [Fact]
    public void The_way_around_is_as_long_as_the_time_it_is_charged()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var state = StreetRoutes.StateOf(world);
        Array.Fill(state.Terrain, 1); // chão igual em toda parte: o tempo cobrado é a distância
        state.Pairs.Clear();
        state.Bends.Clear();
        foreach (var from in Points(world)) foreach (var to in Points(world)) if (from != to) StreetRoutes.Get(world, from, to);
        foreach (var bend in state.Bends.OrderBy(b => b.Key).Select(b => b.Value))
        {
            var cells = bend.CellsOf(state.W);
            Assert.Equal(bend.To, cells[^1]); // os passos guardados levam mesmo à outra ponta
            double charged = Straight(cells[0], cells[^1], state.W) + bend.Extra / state.Base;
            Assert.True(Length(state, cells) <= charged * 1.09, $"{Length(state, cells):F1} células no tempo de {charged:F1}");
        }
        Assert.True(state.Bends.Count > 50, $"voltas medidas {state.Bends.Count}");
    }

    /// <summary>Controle: somando o chão de dentro também no quintal, quem sai da horta pagava duas vezes até o portão (#684; antes, até a porta).</summary>
    [Fact]
    public void The_walk_from_the_yard_to_the_door_is_charged_once()
    {
        var (world, _) = MenuWorlds.Load("cidade-media", 4242);
        var state = StreetRoutes.StateOf(world);
        var street = world.Map.Cells.Select(c => c.Coord).First(c => state.Net[c.Y * state.W + c.X] && state.Kind[c.Y * state.W + c.X] == 0);
        int yards = 0, houses = 0;
        foreach (var cell in world.Map.Cells.Select(c => c.Coord))
        {
            int i = cell.Y * state.W + cell.X;
            if (state.Kind[i] == StreetRoutes.Fenced)
            {
                int owner = state.YardOwner[i], door = state.YardGate[state.YardPart[i]].Out;
                if (door < 0) continue;
                var front = new CellCoord(door % state.W, door / state.W);
                if (state.Kind[door] != 0 || Math.Abs(front.X - street.X) + Math.Abs(front.Y - street.Y) < 3 || Math.Max(Math.Abs(cell.X - front.X), Math.Abs(cell.Y - front.Y)) < 2) continue;
                yards++;
                Assert.True(StreetRoutes.CostOf(world, cell, street).Cost > StreetRoutes.CostOf(world, front, street).Cost, $"{cell}: a rota cobra até o portão");
                Assert.Equal(0, StreetRoutes.InsideCost(world, cell, street));
                Assert.Equal(0, StreetRoutes.InsideCost(world, street, cell));
                var home = world.Map.Cells.Select(c => c.Coord).First(c => state.Owner[c.Y * state.W + c.X] == owner);
                if (Math.Max(Math.Abs(cell.X - home.X), Math.Abs(cell.Y - home.Y)) > 1 && Math.Max(Math.Abs(front.X - home.X), Math.Abs(front.Y - home.Y)) > 1)
                    Assert.Equal(StreetRoutes.InsideCost(world, front, home), StreetRoutes.InsideCost(world, cell, home)); // para a própria casa, só o chão de dentro dela
            }
            else if (state.Owner[i] != 0 && StreetRoutes.InsideCost(world, cell, street) > 0) houses++;
            if (yards >= 60 && houses > 0) break;
        }
        Assert.True(yards >= 20 && houses > 0, $"quintais {yards}, casas {houses}");
    }
}
