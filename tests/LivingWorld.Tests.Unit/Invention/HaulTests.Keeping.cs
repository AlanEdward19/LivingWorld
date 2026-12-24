using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#179: o que não pode sumir nem ficar no papel: as mãos que são uma só entre o frete e a obra, a venda e a herança do rebanho, o ganho de
/// calçar e de ceifar, a carga dividida, a encomenda largada e o mundo gravado no meio de tudo isso.</summary>
public partial class HaulTests
{
    // ---- frete e obra

    /// <summary>Uma casa em obra com a turma pedida, sem ninguém em viagem.</summary>
    private static BuildWork Site(WorldState world, TickContext ctx, IEnumerable<NpcId> crew, ResourceType material)
    {
        var home = world.Households.First(h => !h.IsEmpty);
        var city = world.FindActiveCity(home.City)!;
        var work = BuildWorks.Open(world, ctx, city, BuildKind.House, -1, new CellCoord(city.Location.X + 3, city.Location.Y + 3), 0, 0,
            home.Id.Value, home.Head.Value, 480, 0, $"{home.Id.Value}|480|0|0");
        work.MaterialResource = material.Id;
        work.MaterialNeeded = 100;
        work.Crew.Clear();
        work.Helpers.Clear();
        foreach (var id in crew) work.Crew.Add(id.Value);
        return work;
    }

    private static TickContext Ctx(WorldState world, Sink sink) => new(world, world.Rng, world.Scheduler, sink);

    [Fact]
    public void Hands_who_has_a_load_to_fetch_for_a_building_is_not_sent_for_freight_and_the_other_way_around()
    {
        var (world, seller, buyer, _, resource) = Shops();
        world.CurrentDate = world.CurrentDate.AddHours(8); // de dia: de noite ninguém sai para a mata (#205), com ou sem frete
        var crew = seller.Employees.Concat(buyer.Employees).Distinct().ToList();
        var work = Site(world, Ctx(world, new Sink()), crew, resource);
        foreach (var id in crew) work.Hauls.Add(new HaulTrip { Npc = id.Value, X = seller.Location.X, Y = seller.Location.Y, Source = "banca", Seller = seller.Id.Value, Units = 1 });
        Order(world, seller, buyer, resource, 5);
        Assert.Null(world.Invention!.FreightOrders);

        work.Hauls.Clear();
        Order(world, seller, buyer, resource, 5);
        long carrier = Assert.Single(world.Invention.FreightOrders!).CarrierId;
        work.Crew.Clear();
        work.Crew.Add(carrier);
        WorkHaul.Tick(world, Ctx(world, new Sink()), work);
        Assert.Empty(work.Hauls); // o único da turma já vai buscar o frete

        world.Invention.FreightOrders = null;
        WorkHaul.Tick(world, Ctx(world, new Sink()), work);
        Assert.Equal(carrier, Assert.Single(work.Hauls).Npc); // sem o frete, é ele quem vai
    }

    [Theory]
    [InlineData("banca")]
    [InlineData("natureza")]
    public void Hands_full_at_the_source_nothing_is_paid_and_nothing_leaves(string source)
    {
        var (world, seller, _, npc, resource) = Shops();
        var work = Site(world, Ctx(world, new Sink()), [npc.Id], resource);
        world.FindNpc(new NpcId(world.FindHousehold(new HouseholdId(work.Household))!.Head.Value))!.CreditWallet(new Money(10_000));
        seller.SetPrice(resource, 1);
        work.CutStock = 10;
        npc.MoveTo(seller.Location, world.CurrentDate.TotalHours);
        work.Hauls.Add(new HaulTrip { Npc = npc.Id.Value, X = seller.Location.X, Y = seller.Location.Y, Source = source, Seller = seller.Id.Value, Units = 2, GatherHours = 2 });
        Assert.True(Hands.PickUp(world, npc, new ResourceType(1), 1, 10).IsSuccess);
        long coins = world.Npcs.Sum(n => n.Wallet.Amount), stock = seller.Stock[resource], till = seller.Treasury.Amount;

        WorkHaul.Tick(world, Ctx(world, new Sink()), work);

        Assert.Empty(work.Hauls);
        Assert.Equal((coins, stock, till, 10L), (world.Npcs.Sum(n => n.Wallet.Amount), seller.Stock[resource], seller.Treasury.Amount, work.CutStock));
        Assert.Equal((1, 1L), Hands.Of(world, npc));
    }

    [Fact]
    public void Freight_carrier_who_left_the_job_keeps_the_load_and_the_order_that_nobody_moves_ends()
    {
        var (world, seller, buyer, _, resource) = Shops();
        Order(world, seller, buyer, resource, 5);
        var npc = world.FindNpc(new NpcId(world.Invention!.FreightOrders![0].CarrierId))!;
        npc.MoveTo(seller.Location, world.CurrentDate.TotalHours);
        Freight.OnArrived(world, npc, seller.Location);
        Assert.True(world.Invention.FreightOrders![0].Loaded);
        long held = Hands.Of(world, npc).Quantity, home = HomeOf(world, npc).Stock.GetValueOrDefault(resource);
        foreach (var shop in new[] { seller, buyer }) shop.Fire(npc.Id);
        npc.Fire();
        Freight.Day(world);
        Assert.Null(world.Invention.FreightOrders);
        Assert.False(Hands.Busy(world, npc));
        Assert.Equal(home + held, HomeOf(world, npc).Stock.GetValueOrDefault(resource));

        Order(world, seller, buyer, resource, 5);
        world.FindNpc(new NpcId(world.Invention.FreightOrders![0].CarrierId))!.MoveTo(new CellCoord(0, 0), world.CurrentDate.TotalHours);
        world.CurrentDate = world.CurrentDate.AddHours(Haul.FreightPatienceDays * world.Calendar.HoursPerDay);
        Freight.Day(world);
        Assert.NotNull(world.Invention.FreightOrders); // no último dia ainda espera
        world.CurrentDate = world.CurrentDate.AddHours(1);
        Freight.Day(world);
        Assert.Null(world.Invention.FreightOrders);
        Assert.Equal(2, world.InventionTally.FreightDropped);
    }

    // ---- rebanho

    private static HaulRules Quiet => Haul with { CommonsHectares = 4000, Animals = [Ox with { StartPer100Homes = 0, BirthPm = 0, DeathPm = 0 }] };

    [Fact]
    public void Herd_more_than_a_house_keeps_is_sold_to_one_that_has_none_and_the_coins_change_hands()
    {
        var (world, ctx, sink) = NewWorld(On with { Haul = Quiet });
        var seller = HomeOf(world, Adults(world)[0]);
        var owner = world.FindNpc(seller.Head)!;
        for (int i = 0; i < Haul.KeepPerHome + 1; i++) GiveAnimal(world, owner, Ox);
        var buyer = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.City == seller.City && h.Id != seller.Id).OrderBy(h => h.Id.Value).First();
        world.FindNpc(buyer.Head)!.CreditWallet(new Money(1_000_000));
        long coins = world.Npcs.Sum(n => n.Wallet.Amount), purse = owner.Wallet.Amount;

        Months(world, ctx, 1);

        Assert.Equal(Haul.KeepPerHome, world.Invention!.HerdOf(seller.Id.Value)!.Count);
        var sold = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DraftAnimalSold);
        long price = long.Parse(sold.Payload.Split('|')[4], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(price > 0);
        Assert.Equal(purse + price, owner.Wallet.Amount);
        Assert.Equal(coins, world.Npcs.Sum(n => n.Wallet.Amount));
        Assert.Single(world.Invention.HerdOf(long.Parse(sold.Payload.Split('|')[3], System.Globalization.CultureInfo.InvariantCulture))!);
        Months(world, ctx, 1);
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DraftAnimalSold); // o que mantém não vende
    }

    [Fact]
    public void Herd_of_a_house_that_ends_goes_with_who_left_it_and_without_anyone_to_another_house_of_the_city()
    {
        var (world, ctx, _) = NewWorld(On with { Haul = Quiet });
        var old = world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Members.Count).ThenBy(h => h.Id.Value).First();
        var next = world.Households.Where(h => !h.IsEmpty && h.City == old.City && h.Id != old.Id).OrderBy(h => h.Id.Value).First();
        var head = world.FindNpc(old.Head)!;
        long ox = GiveAnimal(world, head, Ox);
        world.Invention!.Store(old.Id.Value, 1, 500);
        long had = world.Invention.StoredGrams(next.Id.Value, 1);
        Assert.Equal(0, next.Id.Value); // a casa 0 herda como qualquer outra
        foreach (var id in old.Members.ToList())
        {
            old.RemoveMember(id);
            world.FindNpc(id)!.LeaveHousehold(world.CurrentDate);
        }
        next.AddMember(head.Id);
        head.JoinHousehold(next.Id);
        HouseholdCleanup.DissolveIfEmpty(world, ctx, old);
        Assert.Equal(next.Id.Value, world.Invention.Herd!.Find(a => a.Id == ox).HouseholdId);
        Assert.Equal(had + 500, world.Invention.StoredGrams(next.Id.Value, 1));

        world.Invention.Herd[0] = world.Invention.Herd[0] with { HouseholdId = 999_999, HolderId = head.Id.Value }; // ninguém ficou com ele
        world.Invention.TouchHerd();
        Months(world, ctx, 1);
        var kept = Assert.Single(world.Invention.Herd);
        Assert.Equal(old.City, world.FindHousehold(new HouseholdId(kept.HouseholdId))!.City);
        Assert.Equal(-1, kept.HolderId);
    }

    // ---- quem tem meio ganha noutros trabalhos

    [Fact]
    public void Carting_a_cart_at_home_raises_what_paving_saves_and_what_its_house_reaps_once()
    {
        var (world, _, _) = NewWorld();
        var home = world.Households.Where(h => h.Members.Count(m => world.FindNpc(m) is { IsAlive: true }) >= 2).OrderBy(h => h.Id.Value).First();
        var hands = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).Take(2).ToList();
        Assert.Equal(0, Transport.PavingGain(world, home.City, GroundSurface.Stone));
        Assert.Equal(1.0, Transport.ReapingGain(world, hands, hands[0], home.Location));

        GiveCart(world, hands[0]);

        double stone = Transport.PavingGain(world, home.City, GroundSurface.Stone), gravel = Transport.PavingGain(world, home.City, GroundSurface.Gravel);
        Assert.True(stone > gravel && gravel > 0, $"pedra {stone} cascalho {gravel}");
        Assert.InRange(Transport.ReapingGain(world, hands, hands[0], home.Location), 1.0001, 1000.0 / (1000 - Haul.CartingPm));
        Assert.Equal(1.0, Transport.ReapingGain(world, hands, hands[1], home.Location)); // o mesmo carro não ceifa duas vezes
    }

    [Fact]
    public void Purchase_is_split_with_who_went_along_up_to_what_the_arms_hold()
    {
        var (world, _, _) = NewWorld();
        int age = world.NaturalWaterRules.Fetch.MinAgeYears;
        var home = world.Households.Where(h => h.Members.Count(m => world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= age) >= 2).OrderBy(h => h.Id.Value).First();
        var able = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= age).Take(2).ToList();
        var market = Road(world, home, GroundSurface.Dirt);
        foreach (var id in home.Members) world.FindNpc(id)!.MoveTo(home.Location, 0);
        foreach (var npc in able) npc.MoveTo(market, 0);
        long arms = On.FootCarryKg * 1000L;

        Transport.Bought(world, able[0], home, market, arms);
        Assert.Equal((arms / 2, arms / 2), (world.Invention!.TripGrams(able[0].Id.Value), world.Invention.TripGrams(able[1].Id.Value)));

        foreach (var npc in able) world.Invention.Unlead(npc.Id.Value);
        Transport.Bought(world, able[0], home, market, arms * 5);
        Assert.Equal((arms * 4, arms), (world.Invention.TripGrams(able[0].Id.Value), world.Invention.TripGrams(able[1].Id.Value)));
    }

    // ---- o mundo gravado

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saved_in_the_middle_of_a_freight_with_a_herd_the_world_reopens_the_same_and_goes_on_the_same(bool positional)
    {
        var (world, seller, buyer, npc, resource) = Shops();
        DraftHerd.Month(world, Ctx(world, new Sink()));
        world.Invention!.Lead(npc.Id.Value, GiveAnimal(world, npc, Donkey));
        world.Invention.AddTripGrams(npc.Id.Value, 3_000);
        Order(world, seller, buyer, resource, 5);
        world.Invention.FreightOrders![0] = world.Invention.FreightOrders[0] with { CarrierId = npc.Id.Value };
        npc.MoveTo(seller.Location, world.CurrentDate.TotalHours);
        Freight.OnArrived(world, npc, seller.Location);
        Assert.True(world.Invention.FreightOrders![0].Loaded);

        var again = positional ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        var (a, b) = (world.Invention, again.Invention!);
        Assert.NotEmpty(a.Herd!);
        Assert.NotEmpty(a.Pastures!);
        Assert.NotEmpty(a.Drovers!);
        Assert.Equal(a.Herd!, b.Herd!);
        Assert.Equal(a.Pastures!, b.Pastures!);
        Assert.Equal(a.Drovers!, b.Drovers!);
        Assert.Equal(a.TripLoads!, b.TripLoads!);
        Assert.Equal(a.FreightOrders, b.FreightOrders!);
        Assert.Equal((a.LastAnimalId, a.LastFreightId), (b.LastAnimalId, b.LastFreightId));
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(world.InventionRules!.Haul), System.Text.Json.JsonSerializer.Serialize(again.InventionRules!.Haul));

        foreach (var w in new[] { world, again })
        {
            var carrier = w.FindNpc(npc.Id)!;
            carrier.MoveTo(buyer.Location, w.CurrentDate.TotalHours);
            Freight.OnArrived(w, carrier, buyer.Location);
            Assert.Equal(5, w.FindWorkplace(buyer.Id)!.Stock.GetValueOrDefault(resource));
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }
}
