using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>As lojas de rua dos mundos de hoje (#1534 e #1281) ficam no lote delas: nem em cima da rua, nem de outro prédio, e com a rua diante da porta.</summary>
public class StorefrontTests
{
    private const int FirstStoreType = 210;

    [Theory]
    [MemberData(nameof(MenuScenarioTests.Careers), MemberType = typeof(MenuScenarioTests))]
    public void Every_store_has_its_own_lot_by_the_street(string id)
    {
        var (world, _) = ScenarioLoaderV2.LoadWorld(new PackLibrary(null).Open(DefaultPeriodSeeder.DataPayloadFor(id)!).Value!).Value;
        var streets = CityStreets.AllStreetCells(world).ToHashSet();
        var ground = world.Buildings.Where(b => b.Position is not null).ToDictionary(b => b.Id, Cells);
        var stores = world.Buildings.Where(b => b.BuildingTypeId >= FirstStoreType && b.Position is not null).ToList();
        Assert.NotEmpty(stores);
        Assert.All(stores, store =>
        {
            Assert.DoesNotContain(ground[store.Id], streets.Contains);
            Assert.DoesNotContain(ground, other => other.Key != store.Id && other.Value.Overlaps(ground[store.Id]));
            int front = store.Orientation == 180 ? ground[store.Id].Min(c => c.Y) : ground[store.Id].Max(c => c.Y), step = store.Orientation == 180 ? -1 : 1;
            var door = ground[store.Id].Where(c => c.Y == front).ToList();
            Assert.Contains(door, c => Enumerable.Range(1, 5).Any(far => streets.Contains(new CellCoord(c.X, c.Y + step * far))));
        });
    }

    private static HashSet<CellCoord> Cells(Building b) =>
        [.. BuildingFootprintGenerator.Generate(b.Id, b.BuildingTypeId, b.Orientation ?? 0, b.Shape).Select(c => new CellCoord(b.Position!.Value.X + c.Cell.X, b.Position.Value.Y + c.Cell.Y))];
}
