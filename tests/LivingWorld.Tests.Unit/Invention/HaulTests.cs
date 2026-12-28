using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#179: levar carga como trabalho de verdade: o meio (costas, animal, carroça), o piso, a lama, o vau, a escolha pelo tempo total, o
/// rebanho, o frete entre oficinas e o desgaste pelo uso.</summary>
public partial class HaulTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static readonly InventionRules Cargo = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);
    private static readonly HaulRules Haul = new();
    private static readonly InventionRules On = Cargo with { Haul = Haul };
    private static DraftSpecies Ox => Haul.Animals[0];
    private static DraftSpecies Donkey => Haul.Animals[1];

    private static (WorldState World, TickContext Ctx, Sink Sink) NewWorld(InventionRules? rules = null, ulong seed = 1)
    {
        var (world, _) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: rules ?? On);
        var sink = new Sink();
        return (world, new TickContext(world, world.Rng, world.Scheduler, sink), sink);
    }

    private static Household HomeOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static List<Npc> Adults(WorldState world) => world.Npcs
        .Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).ToList();

    /// <summary>Uma carroça de duas rodas de tábua e eixo.</summary>
    private static List<DesignPart> CartParts(int wheels = 2)
    {
        var wood = On.Materials.First(m => !m.CoatingOnly && m.NaturalShape == PartShape.Cylinder && m.TensileMPa >= 30);
        var deck = new DesignPart(PartShape.Box, 1000, 600, 40, 0, (short)wood.Id, 0, JointKind.Fixed, -1, 0, 0, 0);
        var wheel = new DesignPart(PartShape.Cylinder, 60, 300, 300, 0, (short)wood.Id, 0, JointKind.Axle, 0, 470, 0, -300);
        return wheels == 2 ? [deck, wheel, wheel with { OffsetXMm = -470 }] : [deck, wheel with { OffsetXMm = 0 }];
    }

    private static long GiveCart(WorldState world, Npc npc, long expires = 1_000_000)
    {
        var ledger = world.Invention!;
        var design = Design.Create(CartParts(), npc.Id.Value, 1, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkHaulDesign(design.Id);
        ledger.Learn(new KnownDesign(npc.Id.Value, design.Id, 1000, DesignOrigin.Invented, 1));
        long id = ledger.NextItemId++;
        ledger.Items.Add(new CraftedItem(id, design.Id, npc.Household!.Value.Value, npc.City, 1, expires, 1000));
        ledger.Touch();
        return id;
    }

    private static long GiveAnimal(WorldState world, Npc npc, DraftSpecies species, bool female = false, int trained = 1000)
    {
        var ledger = world.Invention!;
        ledger.Herd ??= [];
        ledger.Herd.Add(new DraftAnimal(++ledger.LastAnimalId, species.Id, npc.Household!.Value.Value, npc.City,
            world.CurrentDate.TotalHours - 2000L * world.Calendar.HoursPerDay, female, (short)trained, 1000));
        ledger.TouchHerd();
        return ledger.LastAnimalId;
    }

    private static Means Cart(DraftSpecies? animal = null) =>
        new(PhysicsEvaluator.Pull(CartParts(), On), 1000, 1, animal, 1000, animal is null ? 0 : 1);

    private static Means Pack(DraftSpecies animal) => new(default, 0, 0, animal, 1000, 1);

    /// <summary>Um lugar aonde se vai por terra seca, com a rota toda no piso pedido.</summary>
    private static CellCoord Road(WorldState world, Household home, GroundSurface surface)
    {
        var target = world.Map.Cells.Where(c => !c.HasWater && c.Coord != home.Location).Select(c => c.Coord)
            .Where(c => WaterCrossing.CellsBetween(world.Map, home.Location, c) == 0 && StreetRoutes.WaterCells(world, home.Location, c) == 0)
            .OrderBy(c => c.Y).ThenBy(c => c.X).First();
        Lay(world, home.Location, target, surface);
        return target;
    }

    private static void Lay(WorldState world, CellCoord from, CellCoord to, GroundSurface surface)
    {
        var ground = world.Ground!;
        foreach (var cell in StreetRoutes.PathOf(world, from, to)) ground.SetSurface(ground.IndexOf(cell), surface);
        ground.SurfaceVersion++;
    }

    // ---- o meio e o piso

    [Fact]
    public void Means_with_an_ox_the_same_cart_carries_more_and_goes_farther_in_a_day_than_pulled_by_hand()
    {
        var road = Transport.Plain(GroundSurface.Dirt, climbPm: 40);
        long byHand = Transport.CapacityG(On, Cart(), road), withOx = Transport.CapacityG(On, Cart(Ox), road);
        Assert.True(withOx > byHand * 3 / 2, $"boi {withOx} g, à mão {byHand} g");

        var (world, _, _) = NewWorld();
        double hand = Transport.PaceFactor(world, Cart(), road, byHand), ox = Transport.PaceFactor(world, Cart(Ox), road, byHand);
        Assert.True(ox < hand, $"com a mesma carga o boi alonga {ox} e a mão {hand}: no mesmo dia vai mais longe");
    }

    [Fact]
    public void Means_on_mud_pull_less_than_on_dirt_and_on_stone_more()
    {
        long stone = Transport.CapacityG(On, Cart(), Transport.Plain(GroundSurface.Stone, climbPm: 40));
        long dirt = Transport.CapacityG(On, Cart(), Transport.Plain(GroundSurface.Dirt, climbPm: 40));
        long mud = Transport.CapacityG(On, Cart(), Transport.Plain(GroundSurface.Dirt, Haul.HeavyMudRollPm, climbPm: 40));
        Assert.True(stone > dirt && dirt > mud, $"pedra {stone} terra {dirt} lama {mud}");
    }

    [Fact]
    public void Means_on_the_same_route_the_loaded_cart_is_faster_on_stone_than_on_dirt_and_in_mud_slower_than_someone_on_foot()
    {
        var (world, _, _) = NewWorld();
        const long load = 60_000;
        double Hours(GroundSurface s, int weather) =>
            Transport.PaceFactor(world, Cart(), Transport.Plain(s, weather), load) * StreetRoutes.FactorOf(world.StreetRules, s);
        double onFoot = StreetRoutes.FactorOf(world.StreetRules, GroundSurface.Dirt)
            * Transport.PaceFactor(world, default(Means), Transport.Plain(GroundSurface.Dirt, Haul.HeavyMudRollPm), 0);
        Assert.True(Hours(GroundSurface.Stone, 1000) < Hours(GroundSurface.Dirt, 1000));
        Assert.True(Hours(GroundSurface.Dirt, Haul.HeavyMudRollPm) > onFoot, "na lama quem vai a pé passa a carroça");
    }

    [Fact]
    public void Means_slope_takes_from_what_is_pulled_and_a_donkey_carries_on_its_back_without_a_road()
    {
        Assert.True(Transport.CapacityG(On, Cart(), Transport.Plain(GroundSurface.Dirt, climbPm: 100))
            < Transport.CapacityG(On, Cart(), Transport.Plain(GroundSurface.Dirt, climbPm: 40)));
        Assert.Equal(Donkey.PackKg * 1000L, Transport.CapacityG(On, Pack(Donkey), Transport.Plain(GroundSurface.None)));
        Assert.Equal(0, Transport.CapacityG(On, Pack(Ox), Transport.Plain(GroundSurface.None))); // o boi do cenário só puxa
    }

    [Fact]
    public void Means_a_deck_on_one_wheel_stands_only_with_hands_holding_it()
    {
        Assert.Equal(GroundMode.Roll, PhysicsEvaluator.Pull(CartParts(wheels: 1), On).Mode);
        Assert.Equal(GroundMode.Drag, PhysicsEvaluator.Pull(CartParts(wheels: 1), On with { Haul = Haul with { HandLiftN = 0 } }).Mode);
        Assert.Equal(GroundMode.Drag, PhysicsEvaluator.Haul(CartParts(wheels: 1), Cargo).Mode); // sem a regra, tomba e arrasta como antes
        Assert.True(PhysicsEvaluator.Pull(CartParts(wheels: 1), On).HoldsG < PhysicsEvaluator.Pull(CartParts(), On).HoldsG, "o que as mãos equilibram é menos que duas rodas");
    }

    [Fact]
    public void Ford_deeper_than_the_cart_stands_blocks_the_cart_before_the_animal()
    {
        var (world, _, _) = NewWorld();
        var home = HomeOf(world, Adults(world)[0]);
        var to = Road(world, home, GroundSurface.Dirt);
        Transport.Way Deep(int mm) => new(new RouteGround { Total = 1, Cells = { [2] = 1 }, DepthMm = mm }, 1000, 1000, 1000, 0, 1);
        Assert.True(Transport.Passes(world, Cart(), Deep(Haul.CartFordMm), home.Location, to));
        Assert.False(Transport.Passes(world, Cart(), Deep(Haul.CartFordMm + 1), home.Location, to));
        Assert.True(Transport.Passes(world, Pack(Donkey), Deep(Haul.CartFordMm + 1), home.Location, to));
        Assert.False(Transport.Passes(world, Pack(Donkey), Deep(Haul.AnimalFordMm + 1), home.Location, to));
    }

    [Fact]
    public void Road_shortens_the_trip_of_someone_who_pulls_a_load()
    {
        var hours = new Dictionary<GroundSurface, double>();
        foreach (var surface in new[] { GroundSurface.Dirt, GroundSurface.Stone })
        {
            var (world, _, _) = NewWorld();
            var npc = Adults(world)[0];
            var home = HomeOf(world, npc);
            npc.MoveTo(home.Location, 0);
            var to = Road(world, home, surface);
            world.Invention!.HoldAlso(npc.Id.Value, GiveCart(world, npc));
            world.Invention.AddTripGrams(npc.Id.Value, 80_000);
            hours[surface] = Mobility.TravelMs(world, npc, home.Location, to, 1.0);
        }
        Assert.True(hours[GroundSurface.Stone] < hours[GroundSurface.Dirt], $"pedra {hours[GroundSurface.Stone]} terra {hours[GroundSurface.Dirt]}");
    }

    // ---- a escolha

    [Fact]
    public void Choice_little_goes_on_the_back_much_goes_with_the_means_and_is_what_takes_less_time_overall()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        npc.MoveTo(home.Location, 0);
        var to = Road(world, home, GroundSurface.Dirt);
        GiveCart(world, npc);
        Assert.False(Transport.Choose(world, npc, home, to, 5_000).Any);
        Assert.True(Transport.Choose(world, npc, home, to, 90_000).HasCart);

        Transport.TakeBest(world, npc, home, to, 90_000);
        Assert.True(world.Invention!.HeldBy(npc.Id.Value) != 0);
        Assert.Equal(1, world.InventionTally.HandcartTrips);
    }

    [Fact]
    public void Choice_without_a_road_the_donkey_goes_and_the_cart_stays()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        npc.MoveTo(home.Location, 0);
        var to = Road(world, home, GroundSurface.None);
        GiveCart(world, npc);
        long donkey = GiveAnimal(world, npc, Donkey);
        Transport.TakeBest(world, npc, home, to, 60_000);
        Assert.Equal(donkey, world.Invention!.LedBy(npc.Id.Value)?.Id);
        Assert.Equal(0, world.Invention.HeldBy(npc.Id.Value));

        PersonalCarry.Unpack(world, npc, home);
        Assert.Null(world.Invention.LedBy(npc.Id.Value)); // em casa, ao curral
    }

    [Fact]
    public void Purchase_brings_home_more_with_the_means_and_weighs_on_the_way_back()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        var market = Road(world, home, GroundSurface.Dirt);
        npc.MoveTo(market, 0);
        foreach (var id in home.Members) if (id != npc.Id) world.FindNpc(id)!.MoveTo(home.Location, 0);
        long bare = InventionMarket.CargoGrams(world, home, market, npc);
        double empty = Mobility.TravelMs(world, npc, market, home.Location, 1.0);
        world.Invention!.Lead(npc.Id.Value, GiveAnimal(world, npc, Donkey));
        Assert.Equal(bare + Donkey.PackKg * 1000L, InventionMarket.CargoGrams(world, home, market, npc));

        world.Invention.Unlead(npc.Id.Value);
        Transport.Bought(world, npc, home, market, 18_000);
        Assert.True(Mobility.TravelMs(world, npc, market, home.Location, 1.0) > empty, "a compra nas costas alonga a volta");
    }

    // ---- desgaste e conserto

    [Fact]
    public void Wear_a_cart_that_hauls_a_lot_breaks_before_the_one_that_stays_home_and_the_repair_gives_the_use_back()
    {
        var (world, _, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        var to = Road(world, home, GroundSurface.Dirt);
        long used = GiveCart(world, npc);
        var design = world.Invention!.Designs[^1];
        long life = InventionSystem.FullLifeTicks(world, design);
        world.Invention.Items[^1] = world.Invention.Items[^1] with { BuiltTick = world.CurrentDate.TotalHours, ExpiresTick = world.CurrentDate.TotalHours + life };
        long parked = GiveCart(world, npc, world.CurrentDate.TotalHours + life);
        long Expires(long id) => world.Invention.Items.Find(i => i.Id == id).ExpiresTick;

        world.Invention.HoldAlso(npc.Id.Value, used);
        world.Invention.AddTripGrams(npc.Id.Value, 80_000);
        long before = Expires(used);
        Transport.OnArrived(world, npc, home.Location, to);
        long perTrip = before - Expires(used);
        Assert.True(perTrip > 0);
        Assert.Equal(before, Expires(parked));

        world.Invention.Wear(used, life / 2);
        PersonalCarry.Unpack(world, npc, home);
        world.FindNpc(home.Head)!.CreditWallet(new Money(1_000_000));
        world.Invention.Learn(new KnownDesign(home.Head.Value, design.Id, 1000, DesignOrigin.Taught, 1));
        foreach (var material in On.Materials.Where(m => !m.CoatingOnly)) world.Invention.Store(home.Id.Value, material.Id, 1_000_000); // madeira guardada
        long Stored() => world.Invention.StoredGrams(home.Id.Value, design.Parts[1].Material);
        long wood = Stored();
        VehicleRepair.Month(world);
        Assert.Equal(1, world.InventionTally.VehicleRepairs);
        Assert.Equal(before, Expires(used)); // volta a vida que o uso levou, e nada além da que o tempo deixa
        Assert.True(Stored() < wood, "a roda nova gasta material");
    }

    // ---- rebanho

    /// <summary>#872: no passo fino, quem vira ou larga a ida com a carroça gasta nela o trecho andado: as duas pernas juntas custam o que cada uma custa, e o chão guarda as duas.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Wear_a_cart_that_turns_or_stops_midway_wears_for_the_road_already_done(bool turns)
    {
        var (world, ctx, _) = NewWorld();
        var npc = Adults(world)[0];
        var home = HomeOf(world, npc);
        var to = Road(world, home, GroundSurface.Dirt);
        long cart = GiveCart(world, npc);
        world.Invention!.HoldAlso(npc.Id.Value, cart);
        world.Invention.AddTripGrams(npc.Id.Value, 80_000);
        long Expires() => world.Invention.Items.Find(i => i.Id == cart).ExpiresTick;
        long Wears(CellCoord from, CellCoord end) { long was = Expires(); Transport.OnArrived(world, npc, from, end); return was - Expires(); }

        world.CurrentDate = world.CurrentDate.AddMilliseconds(WorldMillis.PerHour);
        world.TickDeltaMs = 2000;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.ExitBuilding();
        npc.MoveTo(home.Location, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Travel, now - 600_000);
        npc.SetTravelPurpose(ActionType.Work);
        npc.SetTravelLeg(to, now + 600_000);
        var here = TravelPose.CellAt(world, npc, now);
        Assert.True(here != home.Location && here != to, "a premissa é estar no meio do caminho");
        long first = Wears(home.Location, here), before = Expires();
        int trips = world.Ground!.PendingTripPairs;
        Assert.True(first > 0);

        if (turns)
        {
            var other = world.Workplaces.Select(w => w.Location).First(c => c != to && c != here && c != home.Location);
            Assert.True(BehaviorDecisionSystem.TurnOnTheWay(world, ctx, npc, other, now));
            Assert.Equal((here, now), (npc.TravelOrigin, npc.ActionStartedAtMs));
        }
        else
        {
            Assert.True(BehaviorDecisionSystem.StopOnTheWay(world, ctx, npc, now));
            Assert.Equal((here, ActionType.Idle), (npc.CurrentLocation, npc.CurrentAction!.Value));
        }

        Assert.Equal(first, before - Expires());
        Assert.Equal(trips + 1, world.Ground.PendingTripPairs);
    }

    private static void Months(WorldState world, TickContext ctx, int months)
    {
        for (int m = 0; m < months; m++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
            DraftHerd.Month(world, ctx);
        }
    }

    [Fact]
    public void Herd_starts_from_the_rule_breeds_and_is_limited_by_the_pasture()
    {
        int Survivors(int hectares)
        {
            var (world, ctx, _) = NewWorld(On with { Haul = Haul with { CommonsHectares = hectares } });
            Months(world, ctx, 24);
            return world.Invention!.Herd!.Count;
        }
        int rich = Survivors(400), poor = Survivors(1);
        Assert.True(rich > poor, $"pasto grande {rich}, pasto de um hectare {poor}");
        Assert.True(poor <= 4, $"um hectare não sustenta {poor} animais");
    }

    [Fact]
    public void Herd_calf_is_born_from_a_fed_pair_and_only_obeys_after_someone_trains_it()
    {
        var (world, ctx, sink) = NewWorld(On with { Haul = Haul with { CommonsHectares = 400, Animals = [Ox with { StartPer100Homes = 0, BirthPm = 1000, DeathPm = 0 }] } });
        var npc = Adults(world)[0];
        GiveAnimal(world, npc, Ox, female: true);
        GiveAnimal(world, npc, Ox);
        Months(world, ctx, 1);
        var mother = world.Invention!.Herd![0];
        Assert.True(mother.DueTick > 0);
        world.Invention.Herd[0] = mother with { DueTick = world.CurrentDate.TotalHours };
        Months(world, ctx, 1);
        var calf = Assert.Single(world.Invention.Herd, a => a.BornTick == world.CurrentDate.TotalHours);
        Assert.False(DraftHerd.Works(world, calf));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.DraftAnimalBorn);

        long grown = GiveAnimal(world, npc, Ox, trained: 0);
        Months(world, ctx, 24);
        Assert.True(world.Invention.Herd.Find(a => a.Id == grown).TrainedPm >= 500);
        Assert.True(world.Invention.DroverSkill(npc.Id.Value) > 0 || HomeOf(world, npc).Members.Any(m => world.Invention.DroverSkill(m.Value) > 0));
    }

    // ---- frete

    private static (WorldState World, Workplace Seller, Workplace Buyer, Npc Carrier, ResourceType Resource) Shops()
    {
        var (world, _, _) = NewWorld();
        var resource = new ResourceType(4);
        var shops = world.Workplaces.Where(w => !w.Closed).OrderBy(w => w.Id.Value).ToList();
        var seller = shops[0];
        var buyer = shops.First(w => w.City == seller.City && w.Location != seller.Location);
        var hands = Adults(world).Where(n => n.City == seller.City && n.Employer is null).Take(2).ToList();
        foreach (var (shop, npc) in new[] { (seller, hands[0]), (buyer, hands[1]) }) { shop.Hire(npc.Id); npc.Hire(shop.Id); }
        foreach (var w in new[] { seller, buyer }) w.Withdraw(resource, w.Stock.GetValueOrDefault(resource));
        seller.Deposit(resource, 60, world.EconomyRules);
        buyer.CreditTreasury(new Money(1_000_000));
        return (world, seller, buyer, world.FindNpc(buyer.Employees.OrderBy(e => e.Value).First())!, resource);
    }

    private static void Order(WorldState world, Workplace seller, Workplace buyer, ResourceType resource, long units) =>
        Freight.Request(world, world.FindCity(buyer.City)!, buyer, resource, units, [seller], buyer.Treasury);

    [Fact]
    public void Freight_with_a_carrier_the_input_arrives_and_is_paid_and_nothing_is_lost_on_the_way()
    {
        var (world, seller, buyer, _, resource) = Shops();
        long Total() => seller.Stock.GetValueOrDefault(resource) + buyer.Stock.GetValueOrDefault(resource) + world.Invention!.CarriedTotal(resource.Id);
        long before = Total(), money = seller.Treasury.Amount + buyer.Treasury.Amount;
        long room = Math.Min(30, world.EconomyRules.CapacityOf(resource, buyer.LocationType));
        Order(world, seller, buyer, resource, room);
        var order = Assert.Single(world.Invention!.FreightOrders!);
        Assert.Equal(0, buyer.Stock.GetValueOrDefault(resource)); // nada anda sozinho
        var carrier = world.FindNpc(new NpcId(order.CarrierId))!;
        for (int leg = 0; leg < 60 && Freight.TargetOf(world, carrier) is { } stop; leg++)
        {
            carrier.MoveTo(stop, world.CurrentDate.TotalHours);
            Freight.OnArrived(world, carrier, stop);
            Assert.Equal(before, Total());
        }
        Assert.Equal(room, buyer.Stock.GetValueOrDefault(resource));
        Assert.Equal(money, seller.Treasury.Amount + buyer.Treasury.Amount);
        Assert.Null(world.Invention.FreightOrders);
        Assert.True(world.InventionTally.FreightTrips >= 1);
    }

    [Fact]
    public void Freight_ordered_by_the_first_workshop_goes_to_it_and_not_to_the_city()
    {
        var (world, seller, buyer, _, resource) = Shops();
        if (buyer.Id.Value != 0) (seller, buyer) = (buyer, seller); // a oficina de id 0 compra
        Assert.Equal(0, buyer.Id.Value);
        buyer.Withdraw(resource, buyer.Stock.GetValueOrDefault(resource));
        seller.Deposit(resource, 60, world.EconomyRules);
        buyer.CreditTreasury(new Money(1_000_000));
        long city = world.FindCity(buyer.City)!.Stock.GetValueOrDefault(resource);
        Order(world, seller, buyer, resource, 5);
        var carrier = world.FindNpc(new NpcId(world.Invention!.FreightOrders![0].CarrierId))!;
        foreach (var stop in new[] { seller.Location, buyer.Location })
        {
            carrier.MoveTo(stop, world.CurrentDate.TotalHours);
            Freight.OnArrived(world, carrier, stop);
        }
        Assert.Equal(5, buyer.Stock.GetValueOrDefault(resource));
        Assert.Equal(city, world.FindCity(buyer.City)!.Stock.GetValueOrDefault(resource));
    }

    [Fact]
    public void Freight_for_the_city_from_a_stall_without_workers_is_brought_by_a_resident_the_city_pays()
    {
        var (world, seller, buyer, _, resource) = Shops();
        foreach (var id in seller.Employees.Concat(buyer.Employees).ToList()) world.FindNpc(id)!.Die(world.CurrentDate);
        var city = world.FindCity(seller.City)!;
        city.CreditTreasury(new Money(10_000));
        long stock = city.Stock.GetValueOrDefault(resource);
        long Coins() => city.Treasury.Amount + seller.Treasury.Amount + world.Npcs.Sum(n => n.Wallet.Amount);
        long money = Coins();
        Freight.Request(world, city, null, resource, 5, [seller], city.Treasury);
        var carrier = world.FindNpc(new NpcId(world.Invention!.FreightOrders![0].CarrierId))!;
        Assert.Null(carrier.Employer); // antes quem não tem emprego
        long wallet = carrier.Wallet.Amount;
        foreach (var npc in world.Invention.FreightOrders.Select(o => world.FindNpc(new NpcId(o.CarrierId))!).ToList())
            for (int leg = 0; leg < 60 && Freight.TargetOf(world, npc) is { } stop; leg++)
            {
                npc.MoveTo(stop, world.CurrentDate.TotalHours);
                Freight.OnArrived(world, npc, stop);
            }
        Assert.Equal(stock + 5, city.Stock.GetValueOrDefault(resource));
        Assert.True(carrier.Wallet.Amount > wallet);
        Assert.Equal(money, Coins());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Freight_for_the_city_is_split_among_as_many_carriers_as_the_rule_says(int carriers)
    {
        var (world, seller, _, _, resource) = Shops();
        world.UseInvention(world.InventionRules! with { Haul = Haul with { FreightCarriers = carriers } });
        var city = world.FindCity(seller.City)!;
        city.CreditTreasury(new Money(10_000));
        for (int day = 0; day < 2; day++) // o segundo dia não pede de novo o que já está a caminho
        {
            Freight.Request(world, city, null, resource, 20, [seller], city.Treasury);
            var orders = world.Invention!.FreightOrders!;
            Assert.Equal(carriers, orders.Select(o => o.CarrierId).Distinct().Count());
            Assert.Equal(carriers, orders.Count);
            Assert.Equal(20, orders.Sum(o => o.Units));
        }
    }

    /// <summary>#165: o frete não cai para quem está preso (na cadeia ou num cativeiro), nem fica com ele se o prendem antes de pegar a carga.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Freight_never_goes_to_who_is_held_and_passes_to_another_when_the_carrier_is_taken(bool jailed)
    {
        var (world, seller, buyer, _, resource) = Shops();
        foreach (var id in seller.Employees.Concat(buyer.Employees).ToList()) world.FindNpc(id)!.Die(world.CurrentDate); // só um morador pode ir
        var city = world.FindCity(seller.City)!;
        city.CreditTreasury(new Money(10_000));
        world.UseInvention(world.InventionRules! with { Haul = Haul with { FreightCarriers = 1 } }, world.Invention);
        long Next()
        {
            Freight.Request(world, city, null, resource, 5, [seller], city.Treasury);
            return Assert.Single(world.Invention!.FreightOrders!).CarrierId;
        }

        long first = Next();
        if (jailed) CourtCustody.Put(world, world.FindNpc(new NpcId(first))!, CustodyKind.Sentence, 0, city.Location, null, world.CurrentDate.TotalHours);
        else world.Crime!.Captives = [new Captivity { Victim = first, Offender = -1 }];
        Freight.Day(world); // preso a caminho da banca: a encomenda acaba
        Assert.Null(world.Invention!.FreightOrders);
        Assert.NotEqual(first, Next());
    }

    [Fact]
    public void Freight_carrier_on_the_road_goes_on_after_the_shift_and_stops_only_near_death()
    {
        var (world, seller, buyer, _, resource) = Shops();
        Order(world, seller, buyer, resource, 5);
        var npc = world.FindNpc(new NpcId(world.Invention!.FreightOrders![0].CarrierId))!;
        long now = world.CurrentDate.TotalHours;
        npc.MoveTo(buyer.Location, now);
        var market = MarketIndex.BuildForTick(world);
        ActionType AfterShift() => BehaviorDecisionSystem.NonUrgentCandidate(world, npc, ActionType.Idle, LifeStage.Adult, market);
        long Wake() => NpcWakeScheduler.ComputeNextWakeTick(npc, world.NeedsRules, world.ActionCatalog, now, world, travelArrivalTick: now + 12, lifeStage: LifeStage.Adult);
        npc.SetHunger(100, now);
        npc.SetThirst(100, now);
        npc.SetSleep(100, now);
        npc.SetCurrentAction(ActionType.Travel, now);
        npc.SetTravelPurpose(ActionType.Buy);
        Assert.NotEqual(ActionType.Work, AfterShift()); // quem vai por outro motivo decide como sempre
        Assert.True(Wake() < now + 12);

        npc.SetTravelPurpose(ActionType.Work);
        Assert.Equal(ActionType.Work, AfterShift());
        Assert.Equal(now + 12, Wake()); // nada o acorda antes da chegada
        npc.SetHunger(20, now);
        Assert.True(Freight.Presses(world, npc, now)); // com fome comum, segue
        npc.SetThirst(2, now);
        Assert.False(Freight.Presses(world, npc, now)); // à beira da morte, para
    }

    [Fact]
    public void Freight_without_anyone_to_carry_nothing_arrives()
    {
        var (world, seller, buyer, _, resource) = Shops();
        foreach (var id in seller.Employees.Concat(buyer.Employees).ToList()) world.FindNpc(id)!.Die(world.CurrentDate);
        Order(world, seller, buyer, resource, 10);
        Assert.Null(world.Invention!.FreightOrders);
        Assert.Equal(1, world.InventionTally.FreightNoCarrier);
        Assert.Equal(0, buyer.Stock.GetValueOrDefault(resource));
    }

    [Fact]
    public void Freight_with_a_donkey_takes_fewer_trips_than_on_the_back()
    {
        long Trips(bool donkey)
        {
            var (world, seller, buyer, npc, resource) = Shops();
            if (donkey) world.Invention!.Lead(npc.Id.Value, GiveAnimal(world, npc, Donkey));
            long room = Math.Min(60, world.EconomyRules.CapacityOf(resource, buyer.LocationType));
            Order(world, seller, buyer, resource, room);
            var orders = world.Invention!.FreightOrders!;
            orders[0] = orders[0] with { CarrierId = npc.Id.Value };
            for (int leg = 0; leg < 200 && Freight.TargetOf(world, npc) is { } stop; leg++)
            {
                npc.MoveTo(stop, world.CurrentDate.TotalHours);
                Freight.OnArrived(world, npc, stop);
            }
            Assert.Equal(room, buyer.Stock.GetValueOrDefault(resource));
            return world.InventionTally.FreightTrips;
        }
        long back = Trips(false), pack = Trips(true);
        Assert.True(pack < back, $"burro {pack} idas, costas {back}");
    }

    [Fact]
    public void Freight_that_does_not_fit_in_one_trip_becomes_the_carrying_problem_of_who_carries_it()
    {
        var (world, seller, buyer, npc, resource) = Shops();
        Order(world, seller, buyer, resource, 60);
        world.Invention!.FreightOrders![0] = world.Invention.FreightOrders[0] with { CarrierId = npc.Id.Value };
        npc.MoveTo(seller.Location, world.CurrentDate.TotalHours);
        Freight.OnArrived(world, npc, seller.Location);
        int mind = world.Invention.CarryMindIndex(npc.Id.Value);
        Assert.True(mind >= 0 && world.Invention.CarryMinds[mind] is { FrustrationMinutes: > 0, NeedMl: > 0 });
    }

    // ---- o dado e a compatibilidade

    [Theory]
    [InlineData("DirtRollPm", 0)]
    [InlineData("WearTonKm", 0)]
    [InlineData("FitPm", 1001)]
    [InlineData("ThinDeathTimes", 0)]
    [InlineData("NoSuchField", 1)]
    public void Scenario_block_with_a_bad_field_is_refused_naming_the_field(string field, int value)
    {
        var result = HaulRulesReader.Read(new JsonObject { [field] = value }, cargo: true);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error);
        Assert.Contains("Cargo", HaulRulesReader.Read(new JsonObject(), cargo: false).Error);
    }

    /// <summary>Medido: uma função anônima no caminho da chegada somava 14% de alocação por tick aos mundos sem a regra.</summary>
    [Fact]
    public void Arrival_without_the_block_allocates_nothing()
    {
        var (world, _, _) = NewWorld(Cargo);
        var npc = Adults(world)[0];
        var from = npc.CurrentLocation;
        var to = new CellCoord(from.X + 1, from.Y);
        void Arrive()
        {
            Transport.OnArrived(world, npc, from, to);
            Freight.OnArrived(world, npc, to);
            world.Invention!.Unlead(npc.Id.Value);
        }

        Arrive();
        long allocated = ThreadAllocation.Least(() =>
        {
            for (int i = 0; i < 1000; i++) Arrive();
        });
        Assert.InRange(allocated, 0, 1000); // menos de 1 byte por chegada
    }

    [Fact]
    public void Scenario_without_the_block_says_nothing_about_haul_and_with_it_the_world_differs()
    {
        var off = NewWorld(Cargo);
        var snapshot = WorldSnapshot.Serialize(off.World);
        foreach (var name in new[] { "Haul\"", "Herd", "TripLoads", "Drovers", "Pastures", "FreightOrders" }) Assert.DoesNotContain(name, snapshot);

        var on = NewWorld();
        DraftHerd.Month(on.World, on.Ctx);
        DraftHerd.Month(off.World, off.Ctx);
        Assert.Null(off.World.Invention!.Herd);
        Assert.NotEmpty(on.World.Invention!.Herd!);
        Assert.NotEqual(WorldSnapshot.Serialize(off.World), WorldSnapshot.Serialize(on.World));
    }
}
