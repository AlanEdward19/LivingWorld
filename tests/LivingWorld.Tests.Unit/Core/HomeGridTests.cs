using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Unit.Core;

/// <summary>#842: a casa mais perto sem ordenar a cidade: a mesma ordem da cidade ordenada inteira, vendo só as casas em volta.</summary>
public sealed class HomeGridTests
{
    private static List<Household> Town(int seed, int homes, int side, int from)
    {
        var rng = new Random(seed);
        return [.. Enumerable.Range(1, homes).Select(i => new Household(new HouseholdId(i),
            new CellCoord(from + rng.Next(side), from + rng.Next(side)), new NpcId(i), [new NpcId(i)]))];
    }

    private static long Far(Household h, CellCoord at) => Math.Abs((long)h.Location.X - at.X) + Math.Abs((long)h.Location.Y - at.Y);

    [Theory]
    [InlineData(1, 1, 0)] // uma casa só
    [InlineData(40, 1, 5)] // todas na mesma célula: desempata o id
    [InlineData(60, 9, 0)] // muitos empates
    [InlineData(300, 400, 0)]
    [InlineData(300, 400, -200)] // coordenadas negativas
    [InlineData(1200, 90, 700)]
    public void It_asks_the_houses_in_the_same_order_as_the_whole_town_sorted(int homes, int side, int from)
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var town = Town(seed, homes, side, from);
            var grid = new HomeGrid(1, town);
            var rng = new Random(seed * 31);
            for (int k = 0; k < 8; k++)
            {
                // de dentro e de fora da cidade
                var at = new CellCoord(from + rng.Next(-side, 2 * side + 1), from + rng.Next(-side, 2 * side + 1));
                int keep = rng.Next(1, 5), stop = rng.Next(0, homes + 5);
                var sorted = town.Where(h => h.Id.Value % keep == 0).OrderBy(h => Far(h, at)).ThenBy(h => h.Id.Value).Select(h => h.Id.Value).ToList();
                var asked = new List<long>();
                long? found = grid.First<long>(at, h => h.Id.Value % keep == 0, h => { asked.Add(h.Id.Value); return asked.Count > stop ? h.Id.Value : null; });
                Assert.Equal(sorted.Take(stop + 1), asked);
                Assert.Equal(sorted.Count > stop ? sorted[stop] : null, found);
            }
        }
    }

    [Fact]
    public void It_looks_only_at_the_houses_around_when_the_first_ones_serve()
    {
        var town = Town(7, 2000, 1000, 0);
        var grid = new HomeGrid(1, town);
        for (int i = 0; i < 50; i++)
        {
            int looked = 0;
            Assert.NotNull(grid.First<long>(town[i].Location, _ => { looked++; return true; }, h => h.Id.Value));
            Assert.InRange(looked, 1, 60); // de 2.000
        }
    }

    [Fact]
    public void An_empty_town_has_nobody_to_ask() =>
        Assert.Null(new HomeGrid(1, []).First<long>(new CellCoord(3, 3), _ => true, h => h.Id.Value));
}
