using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#1228: a carga da obra e do frete não prende a pessoa: quem sai de casa para outra coisa a deixa ali e a retoma quando sai para o
/// trabalho. Antes, quem morava só ia e vinha da fonte sem trazer água até morrer de fome com dinheiro no bolso.</summary>
public class LoadAtHomeTests
{
    private static readonly ResourceType Timber = new(3);

    private sealed class NoSink : IWorldEventSink { public void Record(WorldEvent evt) { } }

    private static InventionRules Rules(bool setsDown) =>
        new CargoRules { SetsLoadDown = setsDown ? null : false }.ApplyTo(ScenarioRunner.DefaultInventionRules) with { Haul = new HaulRules() };

    /// <summary>Um adulto em casa, a casa longe da fonte, com três unidades do material de uma obra nas mãos.</summary>
    private static (WorldState World, WorldClock Clock, Npc Npc, Household Home) Loaded(bool setsDown = true)
    {
        var (world, clock) = ScenarioRunner.Create(18, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Rules(setsDown));
        var npc = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20 && n.Household is { } h
                && world.FindHousehold(h) is { IsHomeless: false } home && WaterFetch.SourceFor(world, home.Location) is { } s && s.Cell != home.Location)
            .OrderBy(n => n.Id.Value).First();
        var place = world.FindHousehold(npc.Household!.Value)!;
        npc.MoveTo(place.Location, world.CurrentDate.TotalHours);
        Assert.True(Hands.PickUp(world, npc, Timber, 3, 3, Hands.Work).IsSuccess);
        return (world, clock, npc, place);
    }

    private static void Leave(WorldState world, Npc npc, ActionType? purpose)
    {
        npc.SetTravelPurpose(purpose);
        npc.SetCurrentAction(ActionType.Travel, world.CurrentDate.TotalHours);
        BehaviorDecisionSystem.PackOnDeparture(world, npc, MarketIndex.BuildForTick(world), world.CurrentDate.TotalHours);
    }

    [Fact]
    public void Leaving_home_for_the_market_the_load_stays_and_the_body_can_carry_again()
    {
        var (world, _, npc, home) = Loaded();
        long full = WaterFetch.RoomForWater(world, npc, home), weight = world.Invention!.CarriedGrams(npc.Id.Value, world.InventionRules!);
        Assert.True(weight > 0);

        Leave(world, npc, ActionType.Buy);

        Assert.False(Hands.Busy(world, npc));
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.True(WaterFetch.RoomForWater(world, npc, home) > full);
        Assert.DoesNotContain(LivingWorld.Simulation.Cities.Queries.NpcPackView.Of(world, npc)?.Contents ?? [], c => c.ResourceId == Timber.Id);
    }

    [Fact]
    public void Leaving_home_without_the_rule_the_load_goes_everywhere()
    {
        var (world, _, npc, home) = Loaded(setsDown: false);
        Leave(world, npc, ActionType.Buy);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));
        Assert.Equal(0, WaterFetch.RoomForWater(world, npc, home));
    }

    [Fact]
    public void Leaving_home_for_work_the_same_load_goes_back_to_the_hands()
    {
        var (world, _, npc, _) = Loaded();
        var work = world.Workplaces.First(w => !w.Closed && w.City == npc.City && w.Location != npc.CurrentLocation);
        work.Hire(npc.Id);
        npc.Hire(work.Id);
        Leave(world, npc, ActionType.Buy);
        Assert.False(Hands.Busy(world, npc));
        Leave(world, npc, ActionType.Work);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));
        Assert.Equal(Hands.Work, Hands.OwnerOf(world, npc));
        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void House_of_someone_alone_with_a_load_has_water_and_without_the_rule_it_stays_dry()
    {
        Assert.True(DryHours(setsDown: true) * 4 < DryHours(setsDown: false), $"com a regra {DryHours(true)}, sem {DryHours(false)}");
    }

    private static int DryHours(bool setsDown)
    {
        var (world, clock, npc, home) = Loaded(setsDown);
        foreach (var id in home.Members.Where(m => m != npc.Id).ToList())
        {
            home.RemoveMember(id);
            world.FindNpc(id)!.LeaveHousehold(world.CurrentDate);
        }
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        home.Withdraw(water, home.Stock.GetValueOrDefault(water));
        int dry = 0;
        for (int h = 0; h < 20 * 24 && npc.IsAlive; h++)
        {
            clock.Run(world, 1);
            if (WaterFetch.PotWater(world, home) <= 0) dry++;
        }
        return dry;
    }

    [Fact]
    public void Queue_work_that_ends_gives_back_to_the_square_what_was_on_the_way_or_left_at_home()
    {
        foreach (bool leftAtHome in new[] { false, true })
        {
            var (world, _, npc, _) = Loaded();
            var city = world.FindCity(npc.City)!;
            if (leftAtHome) Leave(world, npc, ActionType.Buy);
            var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
            { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
            long before = city.Stock.GetValueOrDefault(Timber);

            ConstructionWorks.ReturnLeftover(city, project, world);

            Assert.Equal(before + 3, city.Stock.GetValueOrDefault(Timber));
            Assert.False(Hands.Busy(world, npc));
            Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
            Assert.Null(project.Hauls);
        }
    }

    [Fact]
    public void Queue_work_waits_for_the_load_left_at_home_instead_of_losing_the_trip()
    {
        var (world, _, npc, _) = Loaded();
        var city = world.FindCity(npc.City)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        var recipe = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 6, 4).Value!;
        var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
        { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(project.SiteX, project.SiteY), world.CurrentDate.TotalHours);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Single(project.Hauls!);
        Hands.Lift(world, npc);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Equal(3, project.MaterialOnSite![Timber.Id]);
        Assert.Null(project.Hauls);
    }

    [Fact]
    public void Freight_left_at_home_stays_in_the_books_and_is_not_dropped_nor_delivered_from_afar()
    {
        var (world, _, npc, _) = Loaded();
        Hands.Take(world, npc);
        var shop = world.Workplaces.First(w => !w.Closed && w.City == npc.City && w.Location != npc.CurrentLocation);
        shop.Hire(npc.Id);
        npc.Hire(shop.Id);
        Assert.True(Hands.PickUp(world, npc, Timber, 2, 2, Hands.Freight).IsSuccess);
        long total = world.Invention!.CarriedTotal(Timber.Id), stock = shop.Stock.GetValueOrDefault(Timber);
        world.Invention.FreightOrders = [new FreightOrder(1, Timber.Id, 2, shop.Id.Value, shop.Id.Value, npc.City, npc.Id.Value, true, world.CurrentDate.TotalHours)];
        Leave(world, npc, ActionType.Buy);
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id, Hands.Freight));
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        Freight.Day(world);
        Assert.Single(world.Invention.FreightOrders!);
        Assert.Equal(stock, shop.Stock.GetValueOrDefault(Timber));
        Assert.Equal(total, world.Invention.CarriedTotal(Timber.Id));
        Hands.Lift(world, npc);
        Freight.Day(world);
        Assert.Equal(stock + 2, shop.Stock.GetValueOrDefault(Timber));
    }

    [Fact]
    public void Carrier_who_dies_away_leaves_at_home_what_was_already_there()
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(npc.CurrentLocation.X + 5, npc.CurrentLocation.Y), world.CurrentDate.TotalHours);
        long before = home.Stock.GetValueOrDefault(Timber);
        PersonalCarry.Forget(world, npc.Id.Value, new TickContext(world, world.Rng, world.Scheduler, new NoSink()));
        Assert.Equal(before + 3, home.Stock.GetValueOrDefault(Timber));
        Assert.False(world.Invention!.CarriesOrHolds(npc.Id.Value));
    }

    [Fact]
    public void Player_who_takes_the_body_picks_the_load_up_on_the_way_out_and_delivers_it()
    {
        var (world, _, npc, home) = Loaded();
        var city = world.FindCity(npc.City)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        var recipe = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 6, 4).Value!;
        var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
        { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(home.Location, world.CurrentDate.TotalHours);
        Assert.True(npc.Incarnate("jogador").IsSuccess);

        PlayerCommands.TakeTheWheel(world, npc);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));

        npc.MoveTo(new CellCoord(project.SiteX, project.SiteY), world.CurrentDate.TotalHours);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Equal(3, project.MaterialOnSite![Timber.Id]);
        Assert.Null(project.Hauls);
    }

    [Fact]
    public void Player_away_from_home_does_not_reach_the_load_left_there()
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(home.Location.X + 9, home.Location.Y), world.CurrentDate.TotalHours);
        Assert.True(npc.Incarnate("jogador").IsSuccess);
        PlayerCommands.TakeTheWheel(world, npc);
        Assert.False(Hands.Busy(world, npc));
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_changes_house_carries_the_load_out_or_leaves_it_behind(bool present)
    {
        var (world, _, npc, old) = Loaded();
        var city = world.FindCity(npc.City)!;
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(present ? old.Location : new CellCoord(old.Location.X + 9, old.Location.Y), world.CurrentDate.TotalHours);
        bool alone = old.Members.Count == 1;
        long behind = alone ? city.Stock.GetValueOrDefault(Timber) : old.Stock.GetValueOrDefault(Timber);
        old.RemoveMember(npc.Id);
        LivingWorld.Simulation.Population.Family.SoloHousehold.Found(world, npc);

        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.Equal(present ? 3 : 0, Hands.Of(world, npc).Quantity);
        Assert.Equal(behind + (present ? 0 : 3), alone ? city.Stock.GetValueOrDefault(Timber) : old.Stock.GetValueOrDefault(Timber));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void House_that_moves_takes_the_load_in_the_hands_or_with_the_pantry(bool present)
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(present ? home.Location : new CellCoord(home.Location.X + 9, home.Location.Y), world.CurrentDate.TotalHours);
        long before = home.Stock.GetValueOrDefault(Timber);

        world.MoveHousehold(home, home.Dwelling!.Value, new CellCoord(home.Location.X + 40, home.Location.Y));

        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.Equal(present ? 3 : 0, Hands.Of(world, npc).Quantity);
        Assert.Equal(before + (present ? 0 : 3), home.Stock.GetValueOrDefault(Timber));
    }

    [Fact]
    public void Work_that_ends_with_the_hands_full_still_gives_back_the_load_left_at_home()
    {
        var other = new ResourceType(1);
        foreach (bool queue in new[] { true, false })
        {
            var (world, _, npc, home) = Loaded();
            var city = world.FindCity(npc.City)!;
            Leave(world, npc, ActionType.Buy);
            Assert.True(Hands.PickUp(world, npc, other, 1, 1).IsSuccess);
            long square = city.Stock.GetValueOrDefault(Timber), pantry = home.Stock.GetValueOrDefault(Timber);
            if (queue)
                ConstructionWorks.ReturnLeftover(city, new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
                { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] }, world);
            else
                WorkHaul.Release(world, new BuildWork { MaterialResource = Timber.Id, Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Units = 3 }] });

            Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
            Assert.Equal((other.Id, 1L), Hands.Of(world, npc));
            Assert.Equal(square + (queue ? 3 : 0), city.Stock.GetValueOrDefault(Timber));
            Assert.Equal(pantry + (queue ? 0 : 3), home.Stock.GetValueOrDefault(Timber));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saved_world_keeps_the_load_left_at_home(bool positional)
    {
        var (world, _, npc, _) = Loaded();
        Leave(world, npc, ActionType.Buy);
        var back = positional ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(Hands.LeftAtHome(back, back.FindNpc(npc.Id)!, Timber.Id));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }
}
