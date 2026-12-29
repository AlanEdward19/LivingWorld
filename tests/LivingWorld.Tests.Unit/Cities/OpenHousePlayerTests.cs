using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Visits;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.OpenHouseTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#186 e #955: quem um jogador conduz não muda de casa, não paga mesa nem cama e não abre a porta da família sem ordem dele. O que o morador decidiria
/// chega como proposta; o silêncio é recusa.</summary>
public class OpenHousePlayerTests
{
    private static LifeOfferView? Asked(WorldState world, Npc me, string kind) => LifeOffers.For(world, me).SingleOrDefault(o => o.Kind == kind);

    private static void Yes(WorldState world, Npc me, string kind)
    {
        var said = PlayerInteractions.Interact(world, Ctx(world), me, LifeOffers.Kind, Asked(world, me, kind)!.Id, "accept");
        Assert.True(said.IsSuccess, said.ToString());
    }

    /// <summary>Alguém de fora, sozinho e sem teto, com dinheiro, conduzido por um jogador.</summary>
    private static (Npc Me, Household Home) Homeless(WorldState world, Household host)
    {
        var me = Outsider(world, host);
        var before = world.FindHousehold(me.Household!.Value)!;
        before.RemoveMember(me.Id);
        me.LeaveHousehold(world.CurrentDate);
        var alone = new Household(world.NextHouseholdIdAndAdvance(), before.Location, me.Id, [me.Id], new Dictionary<ResourceType, long>(), city: me.City);
        world.AddHousehold(alone);
        me.JoinHousehold(alone.Id);
        alone.Evict(world.CurrentDate.TotalHours);
        me.CreditWallet(new Money(5000));
        Assert.True(me.Incarnate("p1").IsSuccess);
        return (me, alone);
    }

    [Fact]
    public void The_bed_is_an_offer_nobody_is_moved_or_charged_until_the_player_says_yes()
    {
        var (world, _, sink) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0, ReachCells = 10_000, CloseMonths = 1000 });
        var (building, house, host, _) = Opened(world, seats: 0, beds: 1);
        var (me, home) = Homeless(world, host);
        long coins = me.Wallet.Amount;
        for (int i = 0; i < 2; i++) Month(world, sink);
        Assert.Equal(coins, me.Wallet.Amount);
        Assert.True(home.IsHomeless);
        Assert.Empty(house.Guests);

        Assert.Contains(house.BedRent.ToString(System.Globalization.CultureInfo.InvariantCulture), Asked(world, me, LifeOfferActs.Bed)!.Text, StringComparison.Ordinal);
        Yes(world, me, LifeOfferActs.Bed);
        Assert.Equal(building.Id, home.Dwelling);
        Assert.Equal(coins, me.Wallet.Amount); // o primeiro mês se paga no fim dele, como o de todos
        Month(world, sink);
        Assert.Equal(coins - house.BedRent, me.Wallet.Amount);
    }

    /// <summary>A mesma vila, a mesma casa cheia: o morador sai para a cama; o conduzido fica e é perguntado.</summary>
    [Fact]
    public void A_crowded_grown_child_led_by_a_player_stays_in_the_family_until_the_answer()
    {
        foreach (bool led in new[] { false, true })
        {
            var (world, clock, sink) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0, ReachCells = 10_000, CloseMonths = 1000, CrowdPerFloor = 0 });
            clock.Run(world, 72); // já há quem trabalhe
            var (_, house, host, _) = Opened(world, seats: 0, beds: 1);
            var me = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && h != host.Id && world.FindHousehold(h)!.Members.Count > 1
                && LivingWorld.Simulation.Cities.Works.BuildWorks.IsAdult(world, n) && world.HasWork(n)).OrderBy(n => n.Id.Value).First();
            foreach (var other in world.Npcs) if (other.Wallet.Amount > 0) other.TryDebitWallet(other.Wallet); // só um pode pagar
            me.CreditWallet(new Money(5000));
            me.EndMarriage();
            me.EndCourtship();
            var family = world.FindHousehold(me.Household!.Value)!;
            foreach (var id in family.Members.Where(m => m != me.Id).ToList())
                if (world.FindNpc(id) is { } kin && (kin.MotherId == me.Id || kin.FatherId == me.Id)) { family.RemoveMember(id); kin.LeaveHousehold(world.CurrentDate); }
            if (OpenHouseDecision.BedNeed(world, world.StreetRules.OpenHouses!, me, family) is null) Assert.Fail($"premissa: {me.Name} quer uma cama");
            if (led) Assert.True(me.Incarnate("p1").IsSuccess);
            Month(world, sink);
            Assert.Equal(led ? 0 : 1, house.Guests.Count);
            Assert.Equal(led, me.Household == family.Id);
            Assert.Equal(led, Asked(world, me, LifeOfferActs.Bed) is not null);
        }
    }

    [Fact]
    public void Arriving_at_the_table_charges_the_player_nothing_until_the_meal_is_asked_for()
    {
        var (world, _, _) = OpenHouseTests.World();
        var (building, house, home, keeper) = Opened(world, seats: 2);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        home.Deposit(food, 1000);
        Bring(world, keeper, home);
        var me = Bring(world, Outsider(world, home), home);
        me.CreditWallet(new Money(5000));
        Assert.True(me.Incarnate("p1").IsSuccess);
        long tick = world.CurrentDate.TotalHours, coins = me.Wallet.Amount, pantry = home.Stock[food];
        me.SetHunger(5, tick);
        var mine = world.FindHousehold(me.Household!.Value)!;
        mine.Withdraw(food, mine.Stock.GetValueOrDefault(food)); // a despensa dele está vazia

        OpenHouses.Serve(world, me, tick);
        Assert.Equal((coins, pantry, 0), (me.Wallet.Amount, home.Stock[food], house.Served));

        Yes(world, me, LifeOfferActs.Meal);
        Assert.Equal((coins - house.MealPrice, pantry - 1, 1), (me.Wallet.Amount, home.Stock[food], house.Served));
        Assert.True(me.HungerAt(tick) > 50);

        // levar comida é outra pergunta; e, à porta, ele também pode pedir sem esperar que ofereçam
        me.SetHunger(5, tick);
        var ask = LifeRequests.ForSelf(world, me);
        Assert.Contains(ask, v => v.Id.EndsWith($"table:{building.Id.Value}", StringComparison.Ordinal));
        Assert.Contains(ask, v => v.Id.EndsWith($"door:{building.Id.Value}", StringComparison.Ordinal));
        long after = me.Wallet.Amount;
        Assert.NotNull(Asked(world, me, LifeOfferActs.Goods));
        Yes(world, me, LifeOfferActs.Goods);
        Assert.True(me.Wallet.Amount < after);
    }

    [Fact]
    public void The_night_away_from_home_is_paid_only_when_the_player_asked_for_the_bed()
    {
        var (world, _, _) = OpenHouseTests.World(rules: r => r with { LodgeCells = 0 });
        var (building, _, home, keeper) = Opened(world, seats: 0, beds: 1);
        Bring(world, keeper, home);
        var me = Bring(world, Outsider(world, home), home);
        me.CreditWallet(new Money(5000));
        Assert.NotNull(OpenHouses.BedFor(world, me, 1000, long.MaxValue)); // o morador a paga ao dormir
        Assert.True(me.Incarnate("p1").IsSuccess);
        Assert.Null(OpenHouses.BedFor(world, me, 1000, long.MaxValue));
        me.LeaveHousehold(world.CurrentDate);
        var far = new Household(world.NextHouseholdIdAndAdvance(), new CellCoord(home.Location.X + 1, home.Location.Y), me.Id, [me.Id], new Dictionary<ResourceType, long>(), city: me.City);
        world.AddHousehold(far);
        me.JoinHousehold(far.Id); // mora longe daqui
        long coins = me.Wallet.Amount;
        string ask = LifeRequests.ForSelf(world, me).Single(u => u.Id.StartsWith("night:", StringComparison.Ordinal)).Id;
        Assert.True(LifeRequests.Do(world, Ctx(world), me, LifeRequests.Self, ask).IsSuccess);
        var room = OpenHouses.BedFor(world, me, 1000, long.MaxValue)!.Value;
        building.Open!.BedRent *= 10; // o preço subiu depois do pedido: vale o que lhe disseram
        Assert.Equal(room.Nightly, OpenHouses.BedFor(world, me, 1000, long.MaxValue)!.Value.Nightly);

        Assert.True(GuestLodging.TryCharge(world, me, room));
        Assert.Equal(coins - room.Nightly, me.Wallet.Amount);
        Assert.Null(OpenHouses.BedFor(world, me, 1000, long.MaxValue)); // a noite paga acabou: outra é outro pedido
    }

    /// <summary>#186: o jogador que levanta no meio da noite que pediu volta à mesma cama sem pedir nem pagar de novo, mesmo que o dono tenha
    /// fechado a casa nesse meio tempo; a noite seguinte é outro pedido.</summary>
    [Fact]
    public void The_player_who_gets_up_goes_back_to_the_paid_bed_even_after_the_owner_closed_the_house()
    {
        var (world, _, _) = OpenHouseTests.World(rules: r => r with { LodgeCells = 0 });
        var (building, _, home, keeper) = Opened(world, seats: 0, beds: 1);
        Bring(world, keeper, home);
        var me = Bring(world, Outsider(world, home), home);
        me.CreditWallet(new Money(5000));
        me.LeaveHousehold(world.CurrentDate);
        var far = new Household(world.NextHouseholdIdAndAdvance(), new CellCoord(home.Location.X + 9, home.Location.Y), me.Id, [me.Id], new Dictionary<ResourceType, long>(), city: me.City);
        world.AddHousehold(far);
        me.JoinHousehold(far.Id); // mora longe daqui
        Assert.True(me.Incarnate("p1").IsSuccess);
        string ask = LifeRequests.ForSelf(world, me).Single(u => u.Id.StartsWith("night:", StringComparison.Ordinal)).Id;
        Assert.True(LifeRequests.Do(world, Ctx(world), me, LifeRequests.Self, ask).IsSuccess);
        var bed = RestPlaceResolver.Resolve(world, me);
        Assert.Equal((RestPlaceKind.Lodging, building.Id.Value), (bed.Kind, bed.TargetId));
        me.MoveTo(bed.Location, world.CurrentDate.TotalHours);
        int night = world.ActionCatalog.DurationOf(ActionType.Sleep);
        var clock = new WorldClock([]);
        void Sleep(int hours)
        {
            me.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
            clock.Run(world, hours);
            BehaviorDecisionSystem.RestForHoursSlept(world, me, world.ActionCatalog, world.CurrentDate.TotalHours, world.CurrentDate.TotalMilliseconds);
            me.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        }

        long coins = me.Wallet.Amount;
        Sleep(night / 2);
        long paid = coins - me.Wallet.Amount;
        Assert.True(paid > 0);

        building.Open = null; // o dono fechou a casa, a única cama do lugar
        world.TouchBuildings();
        Assert.False(GuestLodging.Exists(world));
        Assert.Equal(bed, RestPlaceResolver.Resolve(world, me));
        Sleep(1);
        Assert.Equal(coins - paid, me.Wallet.Amount);

        clock.Run(world, night);
        Assert.NotEqual(RestPlaceKind.Lodging, RestPlaceResolver.Resolve(world, me).Kind);
        Assert.Equal(coins - paid, me.Wallet.Amount);
    }

    /// <summary>O prazo do sim de receber gente é novo: o salvo que não o traz abre sem ele, com o mesmo hash, e vale um ano.</summary>
    [Fact]
    public void The_months_the_host_agreed_to_are_absent_from_a_save_that_never_had_them()
    {
        var (world, _, _) = OpenHouseTests.World();
        world.UsePlayers(new PlayerRules { Offers = new LifeOfferRules { AnswerDays = 5 } });
        string saved = WorldSnapshot.Serialize(world);
        Assert.Contains("\"AnswerDays\":5", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("HostMonths", saved, StringComparison.Ordinal);
        Assert.Equal(12, WorldSnapshot.Deserialize(saved).PlayerRules!.Offers!.HostMonthsOrDefault);
        world.UsePlayers(new PlayerRules { Offers = new LifeOfferRules { HostMonths = 3 } });
        Assert.Equal(3, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).PlayerRules!.Offers!.HostMonthsOrDefault);
    }

    /// <summary>#147 e #955: a mesa que o jogador fechou não é lugar de lazer de ninguém.</summary>
    [Fact]
    public void A_table_the_player_closed_is_not_a_place_to_unwind()
    {
        var (world, _, _) = OpenHouseTests.World();
        var (_, _, home, keeper) = Opened(world, seats: 2);
        Assert.True(OpenHouses.TableAt(world, home.Location, 2));
        Assert.True(keeper.Incarnate("p1").IsSuccess);
        Assert.False(OpenHouses.TableAt(world, home.Location, 2));
        LifeOffers.Agree(world, LifeOfferActs.DeciderOf(world, home)!, LifeOfferActs.Host, null, home.Id.Value, 0, world.CurrentDate.TotalHours + 24);
        Assert.True(OpenHouses.TableAt(world, home.Location, 2));
    }

    /// <summary>A despensa e o teto da casa em que um jogador assumiu alguém não são vendidos sem ele: sem o sim a porta fica fechada.</summary>
    [Fact]
    public void The_house_of_a_led_person_sells_nothing_until_they_agree_to_keep_it_open()
    {
        var (world, _, sink) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0, ReachCells = 10_000 });
        var (building, house, home, keeper) = Opened(world, seats: 2, beds: 1);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        home.Deposit(food, 1000);
        foreach (var id in home.Members) Bring(world, world.FindNpc(id)!, home);
        var guest = Bring(world, Outsider(world, home), home);
        guest.CreditWallet(new Money(5000));
        long tick = world.CurrentDate.TotalHours, pantry = home.Stock[food];
        guest.SetHunger(5, tick);
        Assert.True(keeper.Incarnate("p1").IsSuccess);

        OpenHouses.Serve(world, guest, tick);
        Assert.Equal((pantry, 0), (home.Stock[food], house.Served));
        Assert.Null(OpenHouses.BedFor(world, guest, 1000, long.MaxValue));

        Yes(world, keeper, LifeOfferActs.Host);
        OpenHouses.Serve(world, guest, tick);
        Assert.Equal(1, house.Served);
        Assert.True(home.Stock[food] < pantry);

        // calado, a porta não abre de novo quando o sim vence: ela fecha por falta de gente
        world.LifeOffers!.Answers.Clear();
        house.CloseMonth();
        for (int i = 0; i <= world.StreetRules.OpenHouses!.CloseMonths && building.Open is not null; i++) Month(world, sink);
        Assert.Null(building.Open);
    }

    [Fact]
    public void No_visitor_pays_for_a_bed_in_the_house_of_a_led_person()
    {
        var s = CityVisitTests.Set();
        CityVisitTests.Free(s);
        s.World.Ground!.Visits = new VisitLedger();
        var visit = new CityVisit(s.Head.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, 0, 0, s.Now, s.Now, s.Now + 48, 1_000);
        var host = VisitSpending.RoomFor(s.World, s.Head, s.Town, visit)!.Host!;
        Assert.True(host.Incarnate("p1").IsSuccess);
        Assert.NotEqual(host.Household, VisitSpending.RoomFor(s.World, s.Head, s.Town, visit)?.Host?.Household);
    }
}
