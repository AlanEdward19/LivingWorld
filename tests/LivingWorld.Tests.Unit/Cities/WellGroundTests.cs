using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#194: o lugar do poço, dos dois lados: ele nunca nasce onde alguém passa, mora ou planta, e ninguém constrói sobre ele.</summary>
public class WellGroundTests
{
    private static City Town(WorldState world) => world.ActiveCities().OrderBy(c => c.Id.Value).First();

    private static void Put(WorldState world, City city, CellCoord cell, long building)
    {
        (world.Ground!.Wells ??= []).Add(new Well { Id = world.Ground.NextWorkId++, City = city.Id.Value, X = cell.X, Y = cell.Y, Building = building, DepthM = 5, Hours = 100, Level = 300 });
        WellSources.Changed(world);
    }

    public static TheoryData<string, ulong> Plans()
    {
        var plans = new TheoryData<string, ulong>();
        for (ulong seed = 1; seed <= 14; seed++) plans.Add("vila-pequena", seed);
        for (ulong seed = 1; seed <= 6; seed++) plans.Add("cidade-media", seed);
        return plans;
    }

    /// <summary>Vinte plantas do menu: todo lugar que a decisão aceita, o da cidade e o de cada quintal, um depois do outro, com os anteriores já
    /// cavados.</summary>
    [Theory]
    [MemberData(nameof(Plans))]
    public void No_well_is_dug_on_a_street_a_square_a_doorstep_a_building_the_water_or_someone_elses_yard(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed, streets: r => r with { PaybackYears = 5000 }); // tudo compensa: o que decide é o lugar
        var wrong = new List<string>();
        int dug = 0;
        foreach (var city in world.ActiveCities().ToList())
        {
            city.CreditTreasury(new Money(1_000_000));
            for (int i = 0; i < 6 && WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id)) is { } plan; i++) Check(city, plan, -1);
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            foreach (var use in WellDecision.UsesOf(world, city.Id))
                if (dug < 40 && WellDecision.Private(world, city, new WellGround(world), bounds, use) is { } plan) Check(city, plan, use.Home.Dwelling!.Value.Value);
        }
        Assert.True(dug > 0, "nenhum poço: o teste não mediu nada");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        void Check(City city, WellPlan plan, long yard)
        {
            if (WellSpots.Wrong(world, plan.Cell, yard) is { } why) wrong.Add($"{plan.Cell}: {why}");
            if (world.Ground!.Wells?.Exists(w => w.Cell == plan.Cell) == true) wrong.Add($"{plan.Cell}: já havia um poço");
            Put(world, city, plan.Cell, yard);
            dug++;
        }
    }

    /// <summary>O chão por onde se entra em casa é o caminho pisado mais perto da porta, e não só a passagem reservada até a rua: o poço também não nasce
    /// ali. Antes nascia (aos 30 dias, na vila pequena, semente 41, e na cidade média, semente 2).</summary>
    [Fact]
    public void No_well_is_dug_on_the_way_people_really_take_to_a_door()
    {
        int onlyWalked = 0;
        foreach (var (period, seed) in new[] { ("vila-pequena", 1UL), ("vila-pequena", 2UL), ("vila-pequena", 3UL), ("vila-pequena", 41UL), ("cidade-media", 2UL),
            ("vila-pequena", 9UL), ("vila-pequena", 11UL) }) // as duas em que ainda se entra por fora da passagem reservada, com o quintal cercado (#674) e o lenheiro (#189)
        {
            var (world, clock) = MenuWorlds.Load(period, seed);
            clock.Run(world, 24 * 30);
            var ground = new WellGround(world);
            var reserved = world.ActiveCities().SelectMany(c => CityStreets.PassagesOf(world, c).Concat(CityStreets.Of(world, c).Cells)).ToHashSet();
            foreach (var building in world.Buildings)
                foreach (var cell in StreetRoutes.AccessGeometryOf(world, building)?.Cells ?? [])
                {
                    Assert.False(ground.Free(cell, yards: 1), $"{period}, semente {seed}, prédio {building.Id.Value}: {cell}");
                    if (!reserved.Contains(cell) && world.Ground!.SurfaceAt(cell) == GroundSurface.None) onlyWalked++;
                }
        }
        Assert.True(onlyWalked > 0, "todo acesso já era passagem ou caminho: o teste não mediu nada");
    }

    /// <summary>O lote que a casa nova escolheria deixa de servir quando há um poço, ou a obra de um, em cima dele; sem poço, é o mesmo.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void A_new_building_never_takes_the_cell_of_a_well_or_of_its_work(ulong seed, bool stillDigging)
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", seed);
        var city = Town(world);
        for (int i = 0; i < 12; i++)
        {
            var (building, origin) = Next();
            Assert.Equal(origin, Next().Origin);
            var cells = BuildingFootprintGenerator.Generate(building).Select(c => new CellCoord(origin.X + c.Cell.X, origin.Y + c.Cell.Y)).ToList();
            var cell = cells[cells.Count / 2];
            if (stillDigging) world.Ground!.Builds.Add(new BuildWork { Id = world.Ground.NextWorkId++, City = city.Id.Value, Kind = BuildKind.Well, Building = -1, Household = -1, X = cell.X, Y = cell.Y });
            else Put(world, city, cell, -1);
        }
        var (last, at) = Next();
        Assert.DoesNotContain(WellGround.CellsOf(world), w => WellSpots.Covers(last, at, w));

        (Building Building, CellCoord Origin) Next()
        {
            int type = LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId;
            var candidate = new Building(new BuildingId(world.NextBuildingId), city.Id, type, 0);
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            var lot = BuildingPlacementResolver.ResolveLot(candidate, city, world, bounds, chooseOrientation: true)!.Value;
            var built = new Building(candidate.Id, city.Id, type, 0, lot.Position, lot.Orientation, croftCells: lot.Croft);
            Assert.DoesNotContain(WellGround.CellsOf(world), w => WellSpots.Covers(built, lot.Position, w));
            return (built, lot.Position);
        }
    }

    /// <summary>O poço não empurra quem já estava lá: prédio sem posição gravada continua onde o motor o deriva.</summary>
    [Fact]
    public void A_well_never_moves_a_building_that_was_already_there()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var city = Town(world);
        world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId, 0));
        var before = CityStreets.Placed(world, city).Select(p => (p.Building.Id, p.Origin, p.Croft)).ToList();
        Put(world, city, before[^1].Origin, -1);
        Assert.Equal(before, CityStreets.Placed(world, city).Select(p => (p.Building.Id, p.Origin, p.Croft)));
    }

    /// <summary>Quem anda pela rede de caminhos contorna o poço: aberto no meio de um trecho usado, nenhum trecho passa mais por ele; tapado, volta.</summary>
    [Fact]
    public void Who_walks_the_paths_goes_around_a_well()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 1);
        clock.Run(world, 24 * 30);
        var state = StreetRoutes.StateOf(world);
        var net = Enumerable.Range(0, state.Walk.Length).Where(i => state.Walk[i]).ToArray();
        Assert.True(net.Length > 20, "sem rede de caminhos o teste não mede nada");
        var (from, to, path) = net.Select(to => (From: net[0], To: to, Path: StreetRoutes.LegPath(state, net[0], to))).MaxBy(l => l.Path.Length);
        int mid = path[path.Length / 2];
        Put(world, Town(world), new CellCoord(mid % state.W, mid / state.W), -1);
        state = StreetRoutes.StateOf(world);
        Assert.False(state.Walk[mid]);
        Assert.DoesNotContain(mid, StreetRoutes.LegPath(state, from, to));
        world.Ground!.Wells!.Clear();
        WellSources.Changed(world);
        Assert.Equal(path, StreetRoutes.LegPath(StreetRoutes.StateOf(world), from, to));
    }
}
