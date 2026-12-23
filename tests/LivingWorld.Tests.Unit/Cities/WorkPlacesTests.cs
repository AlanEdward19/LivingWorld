using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#195: a oficina e a lavoura novas nascem onde a vida de cada dia pede, não no lote mais perto do largo.</summary>
public class WorkPlacesTests
{
    private const int Farm = 1, Forge = 2;
    private static readonly ulong[] Seeds = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static (CellCoord At, WorldState World, City City) Place(ulong seed, int type, bool on, Func<PlaceRules, PlaceRules>? change = null, int crew = 4)
    {
        var (world, _) = MenuWorlds.Load("cidade-media", seed, r => r with { Places = on ? (change ?? (p => p))(PlaceRules.Default) : null });
        var city = world.ActiveCities().OrderBy(c => c.Id.Value).First();
        var id = new BuildingId(world.NextBuildingId);
        var candidate = new Building(id, city.Id, type, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, type, crew));
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        return (WorkPlaces.Resolve(candidate, city, world, bounds, type, crew, founder: null)!.Value.Lot.Position, world, city);
    }

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>Quanto incômodo a obra nova traz a quem ainda não tinha.</summary>
    private static double NewNuisance(WorldState world, CellCoord at) =>
        world.Households.Where(h => !h.IsEmpty).Sum(h =>
            Math.Max(0, WorkPlaces.NuisanceTo(PlaceRules.Default, 1, Apart(h.Location, at)) - WorkPlaces.NuisanceAt(world, h.Location)));

    [Fact]
    public void Rule_off_keeps_the_lot_nearest_to_the_square()
    {
        var (at, world, city) = Place(1, Forge, on: false);
        var id = new BuildingId(world.NextBuildingId);
        var candidate = new Building(id, city.Id, Forge, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, Forge, 4));
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        Assert.Equal(BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true)!.Value.Lot.Position, at);
    }

    [Fact]
    public void New_forge_disturbs_fewer_homes_than_the_lot_by_the_square()
    {
        int better = 0;
        double sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, _) = Place(seed, Forge, on: true);
            var (old, _, _) = Place(seed, Forge, on: false);
            double on = NewNuisance(world, at), off = NewNuisance(world, old);
            sumOn += on;
            sumOff += off;
            if (on <= off) better++;
        }
        Assert.True(better >= 9 && sumOn < sumOff, $"incomoda menos ou igual em {better} de {Seeds.Length}: {sumOn:F1} contra {sumOff:F1}");
    }

    [Fact]
    public void Without_nuisance_the_forge_goes_where_the_walk_of_workers_and_customers_is_shorter()
    {
        int better = 0;
        double sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, _) = Place(seed, Forge, on: true, p => p with { NuisanceByLocationType = new Dictionary<int, double>() });
            var (old, _, _) = Place(seed, Forge, on: false);
            // quem compra a ferramenta é a lavoura, e a turma é a gente sem ofício mais perto
            double Walk(CellCoord cell) => world.Workplaces.Where(w => w.LocationType.Id == Farm).Min(w => StreetRoutes.CostOf(world, w.Location, cell).Cost)
                + world.Households.Where(h => !h.IsEmpty).Select(h => StreetRoutes.CostOf(world, h.Location, cell).Cost).Order().Take(4).Average();
            sumOn += Walk(at);
            sumOff += Walk(old);
            if (Walk(at) <= Walk(old)) better++;
        }
        Assert.True(better >= 8 && sumOn < sumOff, $"caminho menor ou igual em {better} de {Seeds.Length}: {sumOn:F4} contra {sumOff:F4} h");
    }

    [Fact]
    public void New_farm_goes_to_the_edge_where_its_field_takes_less_land_from_the_town()
    {
        int better = 0, sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, city) = Place(seed, Farm, on: true, crew: 20);
            var (old, _, _) = Place(seed, Farm, on: false, crew: 20);
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            int InTown(CellCoord cell)
            {
                int cells = 0;
                for (int dy = -10; dy <= 10; dy++)
                    for (int dx = -10; dx <= 10; dx++)
                        if (bounds.Contains(new CellCoord(cell.X + dx, cell.Y + dy))) cells++;
                return cells;
            }
            int on = InTown(at), off = InTown(old);
            sumOn += on;
            sumOff += off;
            if (on <= off && Apart(at, city.Location) >= Apart(old, city.Location)) better++;
        }
        Assert.True(better >= 9 && sumOn < sumOff, $"mais na borda em {better} de {Seeds.Length}: {sumOn} contra {sumOff} células da vila no campo");
    }

    [Fact]
    public void Same_world_chooses_the_same_lot() => Assert.Equal(Place(5, Forge, on: true).At, Place(5, Forge, on: true).At);

    /// <summary>Épica #687: o mundo gravado antes da regra reabre com o mesmo hash, e nele a regra fica desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_places_reopens_with_the_same_hash_and_the_rule_off()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "Places", "FounderHouse");
        Assert.Equal(1, removed);
        Assert.True(same);
        Assert.Null(reopened.StreetRules.Places);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).StreetRules.Places);
    }
}
