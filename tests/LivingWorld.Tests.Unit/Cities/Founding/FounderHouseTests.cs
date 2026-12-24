using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities.Founding;

/// <summary>#195 (era a #193): a cidade-filha abre o largo na porta de quem liderou a saída.</summary>
public class FounderHouseTests
{
    private const int Seeds = 20;

    private static CityRules Rules(bool on) => CityRules.Create(
        enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
        emigrationRatePerDeficitUnit: 0.1, migrationEmploymentWeight: 1, migrationFoodWeight: 1, migrationSecurityWeight: 1,
        migrationFamilyTiesWeight: 1, foundingConcentrationThreshold: 0.5, foundingResourceThreshold: 0, foundingRouteThreshold: 0,
        foundingDefensibilityThreshold: 0, foundingLeadershipThreshold: 0, organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value! with
    {
        Layout = CityLayoutRules.Default with { Streets = StreetRules.Default with { Places = on ? PlaceRules.Default : null } },
    };

    /// <summary>A mãe em (100,100) e, longe dela, doze casas com uma família cada, espalhadas pela semente; funda a cidade-filha.</summary>
    private static (WorldState World, City Daughter) Found(ulong seed, bool on)
    {
        var map = MapGenerator.Generate(seed, 300, 300, 300,
            new GeographyCatalog(new HashSet<int> { 1 }, new HashSet<int> { 1 }, new HashSet<int>()),
            new CostWeights(1.0, 0.5, new Dictionary<int, double> { [1] = 1.0 }), []).Value!;
        var world = new WorldState(ScenarioRunner.DefaultCalendar, seed, map, ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, cityRules: Rules(on),
            familyRules: ScenarioRunner.DefaultFamilyRules with { Kin = null }); // doze pessoas sós: com o grupo mínimo de famílias (#173) esta vila não nasceria, e aqui se mede a casa de quem funda
        var mother = new City(world.NextCityId(), new CellCoord(100, 100), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(mother);
        var calm = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
        var draw = world.Rng.Stream("teste-fundacao");
        for (int i = 0; i < 12; i++)
        {
            var at = new CellCoord(200 + i % 4 * 12 + (int)(draw.NextDouble() * 4), 200 + i / 4 * 12 + (int)(draw.NextDouble() * 4));
            var house = new Building(world.NextBuildingIdAndAdvance(), mother.Id, PopulationSeeder.InitialHouseBuildingTypeId, 0, at, (int)(draw.NextDouble() * 4));
            world.AddBuilding(house);
            var inside = DwellingCapacity.InteriorCellOf(house, at);
            var head = new Npc(new NpcId(i + 1), $"npc-{i + 1}", Sex.Male, world.CurrentDate.AddYears(-20 - (int)(draw.NextDouble() * 40)), ScenarioRunner.DefaultCulture,
                inside, null, null, new HouseholdId(i + 1), 80, calm, ProfessionType.None, currentLocation: inside, city: mother.Id);
            world.AddNpc(head);
            world.AddHousehold(new Household(new HouseholdId(i + 1), inside, head.Id, [head.Id], city: mother.Id, dwelling: house.Id));
        }
        var system = new SpatialSettlementFoundingSystem();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        // o aglomerado inteiro numa fundação só (o que o agendamento grava: a mãe e os prédios)
        system.HandleEvent(world, ctx, new ScheduledEvent(0, 0, SpatialSettlementFoundingSystem.SystemName,
            $"{mother.Id.Value}|{string.Join(",", world.Buildings.Select(b => b.Id.Value))}"));
        return (world, world.Cities.Single(c => c.Id != mother.Id));
    }

    private static bool FounderIsNearestToTheSquare(WorldState world, City city)
    {
        var home = world.FindHousehold(world.FindNpc(new NpcId(city.FounderId!.Value))!.Household!.Value)!;
        int Depth(Building b) => FounderHouse.StreetDepth(world, city, b.Position!.Value, BuildingFootprintGenerator.Generate(b));
        int own = Depth(world.FindBuilding(home.Dwelling!.Value)!);
        return own < int.MaxValue && world.Buildings.Where(b => b.City == city.Id).All(b => Depth(b) >= own);
    }

    [Fact]
    public void Founding_opens_the_square_at_the_founders_door()
    {
        int on = 0, off = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var (world, city) = Found(seed, on: true);
            Assert.Equal(world.FindHousehold(world.FindNpc(new NpcId(city.FounderId!.Value))!.Household!.Value)!.Dwelling!.Value.Value, city.FounderHouse);
            if (FounderIsNearestToTheSquare(world, city)) on++;
            var (before, old) = Found(seed, on: false);
            Assert.Null(old.FounderHouse);
            if (FounderIsNearestToTheSquare(before, old)) off++;
        }
        Assert.True(on >= 18, $"a casa de quem fundou é a mais perto do largo em {on} de {Seeds} (sem a regra: {off})");
        Assert.True(off < on, $"sem a regra já era assim: {off} de {Seeds}");
    }

    [Fact]
    public void Founders_house_is_worth_more_than_the_same_house_at_the_edge()
    {
        var (world, city) = Found(3, on: true);
        var context = new ValuationContext(world, city);
        var recipe = new BuildingRecipe(new Dictionary<ResourceType, long>(), 1, HousingCapacityProvided: 5)
        { Pricing = new PricingTerms(BaseValue: 1000, CentralityWeight: 0.5, MinMultiplier: 0.1, MaxMultiplier: 3) };
        var house = world.FindBuilding(new BuildingId(city.FounderHouse!.Value))!;
        var farthest = world.Buildings.Where(b => b.City == city.Id).OrderByDescending(b =>
            Math.Max(Math.Abs(b.Position!.Value.X - city.Location.X), Math.Abs(b.Position!.Value.Y - city.Location.Y))).First();
        Assert.True(BuildingValuation.MultiplierOf(context, house, recipe) > BuildingValuation.MultiplierOf(context, farthest, recipe));
    }

    [Fact]
    public void Founder_without_a_house_marks_the_first_one_the_family_moves_into()
    {
        var (world, city) = Found(4, on: true);
        var other = new City(world.NextCityId(), new CellCoord(20, 20), 0, city.Id, AggregatePopulationPool.Empty, founderId: 77);
        world.AddCity(other);
        var npc = new Npc(new NpcId(77), "Dora", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, new CellCoord(20, 20),
            null, null, new HouseholdId(77), 80, Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!, ProfessionType.None,
            currentLocation: new CellCoord(20, 20), city: other.Id);
        world.AddNpc(npc);
        var home = new Household(new HouseholdId(77), new CellCoord(20, 20), npc.Id, [npc.Id], city: other.Id);
        world.AddHousehold(home);
        Assert.True(FounderHouse.Awaits(world, other, home));

        FounderHouse.MovedIn(world, home, new BuildingId(5));

        Assert.Equal(5, other.FounderHouse);
        Assert.False(FounderHouse.Awaits(world, other, home));
    }
}
