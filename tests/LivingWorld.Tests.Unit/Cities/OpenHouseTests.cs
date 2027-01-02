using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#186: o prédio ganha função pelo uso. Uma casa com piso de sobra vê falta perto dela, decide e paga a obra; passa a servir
/// mesa, vender da porta ou alugar cama; cresce, muda de nome e fecha pelo que rende; a oficina nova usa primeiro o piso que já
/// existe. Nenhum tipo de estabelecimento é declarado.</summary>
public class OpenHouseTests
{
    internal sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    internal static (WorldState World, WorldClock Clock, Sink Sink) World(ulong seed = 4, Func<OpenHouseRules, OpenHouseRules?>? rules = null)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed, streets: r => r with { OpenHouses = (rules ?? (x => x))(r.OpenHouses!) });
        world.UseEmergencies(null); // #1369: aqui se mede só a casa aberta: um assalto muda a vida da vila e o dia em que ela abre
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    internal static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    internal static void Month(WorldState world, Sink sink) => new OpenHouseSystem().Tick(world, Ctx(world, sink));

    internal static List<Npc> Adults(WorldState world, Household home) =>
        home.Members.Select(world.FindNpc).Where(n => n is { IsAlive: true } && BuildWorks.IsAdult(world, n)).Cast<Npc>().ToList();

    /// <summary>A primeira casa de família com quem atenda, aberta à mão (os testes do dia a dia não dependem da decisão).</summary>
    internal static (Building Building, OpenHouse House, Household Home, Npc Keeper) Opened(WorldState world, int seats, int beds = 0)
    {
        var home = world.Households.Where(h => h.Dwelling is not null && !h.IsEmpty && OpenHouseDecision.KeeperOf(world, h) is not null
            && OpenHouseDecision.IsHost(world, h, h.Dwelling.Value)).OrderBy(h => h.Id.Value).First();
        var building = world.FindBuilding(home.Dwelling!.Value)!;
        var keeper = OpenHouseDecision.KeeperOf(world, home)!;
        building.Open = new OpenHouse { Household = home.Id.Value, Keeper = keeper.Id.Value, Seats = seats, Beds = beds, MealPrice = 6, BedRent = 40, Why = "teste" };
        building.Open.NamedFor = building.Open.Dominant;
        building.Open.Name = HouseNaming.NameOf(world, building.Open.NamedFor, keeper);
        world.TouchBuildings();
        return (building, building.Open, home, keeper);
    }

    internal static Npc Outsider(WorldState world, Household home) =>
        world.Npcs.Where(n => n.IsAlive && n.Household is { } h && h != home.Id && BuildWorks.IsAdult(world, n)).OrderBy(n => n.Id.Value).First();

    internal static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount);

    /// <summary>Na primeira vila que abre, a partir da semente 2 e sem pular nenhuma; a taxa fica com o cenário abaixo.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void House_with_lonely_neighbours_opens_after_a_paid_work_with_the_whole_causal_chain() =>
        Assert.Contains(Enumerable.Range(FirstSeed, Villages), seed => OpensWithTheWholeChain((ulong)seed));

    /// <summary>A casa abre em ao menos 80% das vilas. São 80 sementes seguidas: com cinco, a mesma taxa passava ou reprovava por acaso.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void In_at_least_four_of_five_villages_some_house_opens()
    {
        int houses = Enumerable.Range(FirstSeed, Villages).AsParallel().Count(seed => OpensWithTheWholeChain((ulong)seed));
        Assert.True(houses * 5 >= Villages * 4, $"casas abertas em {houses} de {Villages} vilas");
    }

    private const int FirstSeed = 2, Villages = 80;

    /// <summary>Abriu alguma casa em dois anos (#205: a obra com ferramenta demora mais)? Se abriu, a cadeia inteira tem de estar lá: a falta, a obra paga e feita por gente, a casa.</summary>
    private static bool OpensWithTheWholeChain(ulong seed)
    {
        var (world, clock, sink) = World(seed, r => r with { MonthlyChance = 1 });
        for (int day = 0; day < 720 && !sink.Events.Exists(e => e.Kind == WorldEventKind.HouseOpened); day++) clock.Run(world, 24);
        if (!sink.Events.Exists(e => e.Kind == WorldEventKind.HouseOpened)) return false;

        var opened = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.HouseOpened);
        var done = Assert.Single(sink.Events, e => e.EventId == opened.CauseEventId);
        Assert.Equal(WorldEventKind.BuildWorkDone, done.Kind);
        var started = Assert.Single(sink.Events, e => e.EventId == done.CauseEventId);
        Assert.Equal(WorldEventKind.BuildWorkStarted, started.Kind);
        var f = done.Payload.Split('|');
        Assert.Equal("reforma", f[2]);
        Assert.True(long.Parse(f[6]) + long.Parse(f[7]) > 0, "a obra foi feita por gente: " + done.Payload);
        var open = world.Buildings.Single(b => b.Id.Value == long.Parse(opened.Payload.Split('|')[0])).Open!;
        Assert.StartsWith("companhia:", open.Why, StringComparison.Ordinal); // a falta que levou a isso
        Assert.True(open.Seats >= 2 && open.Name.Length > 0);
        return true;
    }

    /// <summary>#165: quem está preso não atende uma casa nem procura mesa ou cama; solto, volta a contar.</summary>
    [Fact]
    public void Who_is_in_jail_neither_keeps_a_house_nor_looks_for_one()
    {
        var (world, _, _) = World();
        var (_, _, home, keeper) = Opened(world, seats: 4);
        long now = world.CurrentDate.TotalHours;
        var city = world.FindActiveCity(home.City)!;
        keeper.SetSocial(0, now);
        keeper.CreditWallet(new Money(100_000));
        Assert.Contains(OpenHouseDecision.Read(world, world.StreetRules.OpenHouses!, city, 1, 1).Company, w => w.Npc.Id == keeper.Id);
        LivingWorld.Simulation.Crime.CourtCustody.Put(world, keeper, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 1, city.Location, now + 240, now);
        Assert.NotEqual(keeper.Id, OpenHouseDecision.KeeperOf(world, home)?.Id);
        Assert.DoesNotContain(OpenHouseDecision.Read(world, world.StreetRules.OpenHouses!, city, 1, 1).Company, w => w.Npc.Id == keeper.Id);
    }

    /// <summary>#165, #151: preso, dependente ou aposentado, quem atendia passa a casa a outro da família; sem outro, a casa fecha. O aposentado sozinho
    /// segue atendendo (servir a mesa é leve); o dependente e o preso, não.</summary>
    [Theory]
    [InlineData("preso", false)]
    [InlineData("dependente", false)]
    [InlineData("aposentado", true)]
    public void A_keeper_who_cannot_serve_hands_the_house_over_or_closes_it(string what, bool servesAlone)
    {
        foreach (bool alone in new[] { false, true })
        {
            var (world, _, sink) = World();
            var home = world.Households.Where(h => h.Dwelling is { } d && Adults(world, h).Count >= 2 && OpenHouseDecision.IsHost(world, h, d)).OrderBy(h => h.Id.Value).First();
            var keeper = Adults(world, home)[0];
            var building = world.FindBuilding(home.Dwelling!.Value)!;
            building.Open = new OpenHouse { Household = home.Id.Value, Keeper = keeper.Id.Value, Seats = 2, MealPrice = 6, Why = "teste", Name = "Mesa" };
            world.TouchBuildings();
            if (alone)
                foreach (var other in Adults(world, home).Where(n => n != keeper)) { home.RemoveMember(other.Id); other.LeaveHousehold(world.CurrentDate); }

            long now = world.CurrentDate.TotalHours;
            if (what == "preso")
                LivingWorld.Simulation.Crime.CourtCustody.Put(world, keeper, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 1, world.FindActiveCity(home.City)!.Location, now + 2400, now);
            else
                world.RestoreHouseholdCare(new LivingWorld.Simulation.Population.Family.CareLedger { Elders = [new() { Npc = keeper.Id.Value, Dependent = what == "dependente" }] });

            var guest = Outsider(world, home);
            guest.CreditWallet(new Money(500));
            home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 100);
            Bring(world, guest, home);
            foreach (var id in home.Members) world.FindNpc(id)!.MoveTo(home.Location, now);
            guest.SetHunger(100, now);
            OpenHouses.Serve(world, guest, now);
            Assert.Equal(alone && !servesAlone ? 0 : 1, building.Open.Served);

            Month(world, sink);
            if (alone && !servesAlone)
            {
                Assert.Null(building.Open);
                Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.HouseClosed && e.Payload.Contains("|sem-dono|", StringComparison.Ordinal));
            }
            else if (alone) Assert.Equal(keeper.Id.Value, building.Open!.Keeper);
            else Assert.NotEqual(keeper.Id.Value, building.Open!.Keeper);
        }
    }

    [Fact]
    public void Rule_off_never_opens_a_house()
    {
        var (world, clock, sink) = World(rules: _ => null);
        clock.Run(world, 24 * 180);
        Assert.DoesNotContain(world.Buildings, b => b.Open is not null);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.HouseOpened || e.Payload.Contains("|reforma|", StringComparison.Ordinal));
    }

    [Fact]
    public void Meal_moves_the_coin_to_the_host_and_the_food_out_of_the_pantry()
    {
        var (world, _, _) = World();
        var (_, house, home, keeper) = Opened(world, seats: 1);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        home.Deposit(food, 100);
        keeper.MoveTo(home.Location, world.CurrentDate.TotalHours);
        var guest = Outsider(world, home);
        guest.MoveTo(home.Location, world.CurrentDate.TotalHours);
        guest.CreditWallet(new Money(500));
        long tick = world.CurrentDate.TotalHours;
        guest.SetHunger(5, tick);
        long coins = Coins(world), pantry = home.Stock[food], mine = guest.Wallet.Amount;
        long theirs = world.FindHousehold(guest.Household!.Value)!.Stock.GetValueOrDefault(food);

        OpenHouses.Serve(world, guest, tick);

        long carried = world.FindHousehold(guest.Household!.Value)!.Stock.GetValueOrDefault(food) - theirs;
        Assert.Equal(coins, Coins(world)); // nenhuma moeda nasce ou some
        Assert.Equal(pantry - 1 - carried, home.Stock[food]); // a refeição e o que levou saíram desta despensa
        Assert.Equal(mine - guest.Wallet.Amount, house.Month.Sum());
        Assert.True(guest.HungerAt(tick) > 50);
        Assert.Equal(1, house.Served);

        OpenHouses.Serve(world, Outsider(world, world.FindHousehold(guest.Household!.Value)!) is var other && other.Household != home.Id ? Bring(world, other, home) : guest, tick);
        Assert.Equal(1, house.TurnedAway); // um lugar só nesta hora
    }

    internal static Npc Bring(WorldState world, Npc npc, Household home)
    {
        npc.MoveTo(home.Location, world.CurrentDate.TotalHours);
        return npc;
    }

    /// <summary>#147: para o que a pessoa sente falta, a mesa aberta é lugar de lazer como a taverna; fechada, volta a ser a casa dos outros.</summary>
    [Fact]
    public void An_open_table_is_a_place_of_leisure_for_who_sits_there()
    {
        var (world, _, _) = World();
        var (building, _, home, keeper) = Opened(world, seats: 2);
        var guest = Bring(world, Outsider(world, home), home);
        Assert.Equal(NeedPlace.Venue, InnerNeeds.PlaceOf(world, guest, ActionType.Socialize));
        Assert.NotEqual(NeedPlace.Venue, InnerNeeds.PlaceOf(world, Bring(world, keeper, home), ActionType.Socialize)); // quem atende está em casa
        building.Open = null;
        world.TouchBuildings();
        Assert.NotEqual(NeedPlace.Venue, InnerNeeds.PlaceOf(world, guest, ActionType.Socialize));
    }

    [Fact]
    public void House_without_customers_closes_and_one_without_a_keeper_too()
    {
        var (world, _, sink) = World(rules: r => r with { MonthlyChance = 0 });
        var (building, _, _, _) = Opened(world, seats: 2);
        for (int i = 0; i < world.StreetRules.OpenHouses!.CloseMonths; i++)
        {
            Assert.NotNull(building.Open);
            Month(world, sink);
        }
        Assert.Null(building.Open);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.HouseClosed && e.Payload.Contains("|sem-gente|", StringComparison.Ordinal));

        var (again, house, _, _) = Opened(world, seats: 2);
        house.Household = 999_999;
        Month(world, sink);
        Assert.Null(again.Open);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.HouseClosed && e.Payload.Contains("|sem-dono|", StringComparison.Ordinal));
    }

    [Fact]
    public void Person_without_a_roof_rents_the_bed_pays_by_month_and_leaves_when_the_coin_ends()
    {
        var (world, _, sink) = World(rules: r => r with { MonthlyChance = 0, ReachCells = 10_000 });
        var (building, house, home, keeper) = Opened(world, seats: 0, beds: 1);
        var guest = Outsider(world, home);
        var before = world.FindHousehold(guest.Household!.Value)!;
        before.RemoveMember(guest.Id);
        guest.LeaveHousehold(world.CurrentDate);
        var alone = new Household(world.NextHouseholdIdAndAdvance(), before.Location, guest.Id, [guest.Id], new Dictionary<ResourceType, long>(), city: guest.City);
        world.AddHousehold(alone);
        guest.JoinHousehold(alone.Id);
        alone.Evict(world.CurrentDate.TotalHours);
        guest.CreditWallet(new Money(1000));

        Month(world, sink);
        Assert.Equal(building.Id, alone.Dwelling);
        Assert.Contains(alone.Id.Value, house.Guests);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.BedTaken && e.Payload.EndsWith("|sem-teto", StringComparison.Ordinal));

        long coins = Coins(world), hers = keeper.Wallet.Amount;
        Month(world, sink);
        Assert.Equal(coins, Coins(world));
        Assert.Equal(hers + house.BedRent, keeper.Wallet.Amount);
        Assert.Equal(HouseAct.Bed, house.Dominant);

        guest.TryDebitWallet(guest.Wallet);
        for (int i = 0; i <= world.StreetRules.OpenHouses!.GraceMonths; i++) Month(world, sink);
        Assert.DoesNotContain(alone.Id.Value, house.Guests);
        Assert.NotEqual(building.Id, alone.Dwelling);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.BedLeft && e.Payload.EndsWith("|atraso", StringComparison.Ordinal));
    }

    [Fact]
    public void House_that_turns_people_away_pays_for_a_work_and_grows()
    {
        var (world, _, sink) = World(rules: r => r with { MonthlyChance = 0 });
        var (building, house, home, keeper) = Opened(world, seats: 2);
        keeper.CreditWallet(new Money(1_000_000));
        (house.Served, house.TurnedAway) = (3, 9);
        Month(world, sink);
        var work = Assert.Single(world.Ground!.Builds, w => w.Building == building.Id.Value);
        Assert.Equal((BuildKind.Refit, true), (work.Kind, house.Growing));
        Assert.True(work.HoursLeft > 0);

        int floors = building.Shape?.Floors ?? 1;
        work.Fit!.Floors = 1;
        world.Ground.Builds.Remove(work);
        OpenHouseWorks.Finished(world, Ctx(world, sink), work, building, 0);
        var taller = world.FindBuilding(building.Id)!;
        Assert.Same(house, taller.Open); // a casa segue aberta no prédio que cresceu
        Assert.False(house.Growing);
        if (building.Shape is not null) Assert.Equal(floors + 1, taller.Shape!.Value.Floors);
        Assert.Equal(home.Dwelling, taller.Id);
    }

    [Fact]
    public void New_trade_looks_first_at_the_own_house_then_at_an_idle_building_then_at_a_shop_of_another()
    {
        var (world, _, _) = World();
        var (_, _, home, founder) = Opened(world, seats: 0);
        world.FindBuilding(home.Dwelling!.Value)!.Open = null;
        var roomy = new OpenHouseRules { CellsPerMember = 0, CellsPerWorker = 1 };
        Assert.True(SpareRoom.Cells(world, roomy, world.FindBuilding(home.Dwelling!.Value)!) > 0);

        var (tight, _, _) = World(rules: r => r with { CellsPerMember = 0, CellsPerWorker = 1 });
        var same = tight.FindNpc(founder.Id)!;
        var own = SpareRoom.For(tight, same, 1)!.Value;
        Assert.Equal((same.Household!.Value, true), (tight.Households.First(h => h.Dwelling == own.Building.Id).Id, own.Own));

        var (full, _, _) = World(rules: r => r with { CellsPerMember = 1000, CellsPerWorker = 1 });
        var other = SpareRoom.For(full, full.FindNpc(founder.Id)!, 1)!.Value;
        Assert.DoesNotContain(full.Households, h => h.Dwelling == other.Building.Id && !h.IsEmpty); // nunca a casa de outra família
        Assert.False(other.Own);

        var (off, _, _) = World(rules: r => r with { WorkshopInside = false });
        Assert.Null(SpareRoom.For(off, off.FindNpc(founder.Id)!, 1));
    }

    /// <summary>A oficina dentro de casa fica noutra célula do mesmo prédio. Quem acabava o turno já estava "em casa", deitava ali e não
    /// descansava: dias de sono zerado e a saúde caindo de hora em hora.</summary>
    [Fact]
    public void Who_works_inside_the_own_home_sleeps_there_and_rests()
    {
        var (world, _) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(12, initialPopulation: 100);
        long now = world.CurrentDate.TotalHours;
        var home = world.Households.Where(h => !h.IsEmpty && h.Dwelling is { } d && world.FindBuilding(d) is { Position: { } at } && at != h.Location
            && Adults(world, h).Count > 0).OrderBy(h => h.Id.Value).First();
        var building = world.FindBuilding(home.Dwelling!.Value)!;
        var worker = Adults(world, home)[0];
        void LieDownAt(Npc npc)
        {
            npc.MoveTo(building.Position!.Value, now);
            npc.EnterBuilding(building.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(0, 0));
            npc.SetSleep(0, now);
            LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.ApplySleep(world, npc, now);
        }

        LieDownAt(worker);
        Assert.True(worker.SleepAt(now) >= 90, $"sono {worker.SleepAt(now)}");

        var stranger = Outsider(world, home); // na casa dos outros não é a cama dele
        LieDownAt(stranger);
        Assert.Equal(0, stranger.SleepAt(now));
    }

    [Fact]
    public void Name_and_description_come_from_what_earns_most_and_the_language_of_the_keeper()
    {
        var (world, _, sink) = World(rules: r => r with { MonthlyChance = 0 });
        var (building, house, _, keeper) = Opened(world, seats: 2, beds: 1);
        string meal = house.Name;
        Assert.EndsWith(" de " + keeper.Name.Split(' ')[0], meal, StringComparison.Ordinal);
        Assert.Equal(meal, HouseNaming.NameOf(world, HouseAct.Meal, keeper)); // a mesma palavra para o mesmo verbo
        Assert.Equal("casa de mesa e pouso", HouseNaming.Describe(world, building));

        house.Served = 1;
        house.Earn(HouseAct.Bed, 900);
        Month(world, sink);
        Assert.Equal("casa de pouso e mesa", HouseNaming.Describe(world, building));
        Assert.NotEqual(meal, house.Name);
    }

    [Fact]
    public void Open_house_survives_the_snapshot_and_enters_the_hash()
    {
        var (world, _, _) = World();
        string shut = WorldSnapshot.CanonicalHash(world);
        var (building, house, home, keeper) = Opened(world, seats: 3, beds: 1);
        string open = WorldSnapshot.CanonicalHash(world);
        Assert.NotEqual(shut, open);

        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 100);
        keeper.MoveTo(home.Location, world.CurrentDate.TotalHours);
        var guest = Bring(world, Outsider(world, home), home);
        guest.CreditWallet(new Money(500));
        string before = WorldSnapshot.CanonicalHash(world);
        OpenHouses.Serve(world, guest, world.CurrentDate.TotalHours);
        Assert.Equal(1, house.Served);
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
        Assert.Equal((house.Name, 1, 3), (loaded.FindBuilding(building.Id)!.Open!.Name, loaded.FindBuilding(building.Id)!.Open!.Served, loaded.FindBuilding(building.Id)!.Open!.Seats));
    }

    [Fact]
    public void Client_reads_the_use_of_the_building_and_nothing_when_it_has_none()
    {
        var (world, _, _) = World();
        var (building, house, _, keeper) = Opened(world, seats: 3, beds: 1);
        var states = ObservableProjector.BuildingStates(new ObservableContext(world), world.Buildings.ToList());
        var use = states.Single(s => s.BuildingId == building.Id.Value).Use!;
        Assert.Equal((house.Name, "casa de mesa e pouso", 3, 1, keeper.Id.Value), (use.Name, use.Label, use.Seats, use.Beds, use.KeeperId!.Value));
        Assert.Contains(states, s => s.Use is null);
        var again = ObservableProjector.BuildingStates(new ObservableContext(world), world.Buildings.ToList(),
            id => states.FirstOrDefault(s => s.BuildingId == id));
        Assert.Same(states.Single(s => s.BuildingId == building.Id.Value), again.Single(s => s.BuildingId == building.Id.Value)); // nada mudou, nada vai no delta
    }

    /// <summary>Épica #687: o mundo gravado antes da regra reabre com o mesmo hash, e nele a regra fica desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_open_houses_reopens_with_the_same_hash_and_the_rule_off()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "OpenHouses");
        Assert.Equal(1, removed);
        Assert.True(same);
        Assert.Null(reopened.StreetRules.OpenHouses);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).StreetRules.OpenHouses);
    }
}
