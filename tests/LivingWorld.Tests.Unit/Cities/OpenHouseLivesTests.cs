using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Visits;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Tenure;
using LivingWorld.Simulation.Population.Family;
using static LivingWorld.Tests.Unit.Cities.OpenHouseTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1339: a casa aberta (#186) encontra o visitante (#204), a posse (#171), a cadeia (#165), o criado (#192) e as crianças da casa (#1297).</summary>
public class OpenHouseLivesTests
{
    private static LifeStage StageOf(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));

    private static bool Cared(WorldState world, Npc kid) =>
        HouseholdRedistribution.HasLivingAdultOrElder(world, world.FindHousehold(kid.Household!.Value)!, world.LifeStageRules, world.CurrentDate);

    /// <summary>De longe de casa, o visitante acha primeiro a cama da casa aberta: a moeda vai a quem a mantém e nada estoura.</summary>
    [Fact]
    public void A_visitor_far_from_home_pays_the_keeper_of_the_open_house()
    {
        var s = CityVisitTests.Set(on: true);
        CityVisitTests.Free(s);
        var npc = s.Head;
        var host = s.World.Households.Where(h => h.City == s.Town.Id && h.Dwelling is { } d && OpenHouseDecision.IsHost(s.World, h, d) && OpenHouseDecision.KeeperOf(s.World, h) is not null)
            .OrderBy(h => h.Id.Value).First();
        var keeper = OpenHouseDecision.KeeperOf(s.World, host)!;
        var building = s.World.FindBuilding(host.Dwelling!.Value)!;
        building.Open = new OpenHouse { Household = host.Id.Value, Keeper = keeper.Id.Value, Beds = 1, MealPrice = 6, BedRent = 40, Why = "teste", Name = "Pouso" };
        s.World.TouchBuildings();
        npc.MoveTo(host.Location, s.Now);
        s.World.Ground!.Visits = new VisitLedger();
        var visit = new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, host.Location.X, host.Location.Y, s.Now, s.Now, s.Now + 48, 1_000);
        s.World.Ground.Visits.Put(visit);

        // a cama de quem está a mais de LodgeCells de casa; o mapa pequeno não chega a 200, então a regra desce no dado
        var room = OpenHouses.BedFor(s.World, npc, s.World.StreetRules.OpenHouses!.LodgeCells + 1, long.MaxValue)!.Value;
        Assert.Null(room.Landlord);
        long mine = npc.Wallet.Amount, theirs = keeper.Wallet.Amount;
        Assert.True(VisitSpending.PayBed(s.World, npc, new VisitSpending.Bed(room.Cell, room.Nightly, room, null), ref visit, s.Now));
        Assert.Equal((mine - room.Nightly, theirs + room.Nightly), (npc.Wallet.Amount, keeper.Wallet.Amount));
        Assert.Equal((room.Nightly, 1), (visit.Lodging, visit.Nights));
        Assert.Equal(1, building.Open.Served); // a casa sabe que atendeu: não fecha por falta de gente
    }

    /// <summary>A cama paga é um lugar: na banca do mercado, na mesma noite, dorme-se no chão; e quem está noutro ponto volta à cama.</summary>
    [Fact]
    public void The_paid_bed_is_slept_in_only_where_it_is()
    {
        var s = CityVisitTests.Set();
        CityVisitTests.Free(s);
        var npc = s.Head;
        var bed = s.World.Households.First(h => h.City == s.Town.Id && h.Dwelling is not null).Location;
        var stall = s.World.Workplaces.First(w => w.City == s.Town.Id && w.Location != bed).Location;
        s.World.Ground!.Visits = new VisitLedger();
        s.World.Ground.Visits.Put(new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, stall.X, stall.Y, s.Now, s.Now, s.Now + 48, 1_000,
            Nights: 1, BedUntil: s.Now + 16, BedX: bed.X, BedY: bed.Y));
        npc.SetHunger(100, s.Now);
        npc.SetThirst(100, s.Now);
        double At(CellCoord cell) { npc.ExitBuilding(); npc.MoveTo(cell, s.Now); return CityVisits.Bed(s.World, npc)!.Value.RecoveryEfficiency; }
        Assert.Equal(s.World.RestPlaceCatalog.GroundEfficiency, At(stall));
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Travel, CityVisits.Steer(s.World, Ctx(s.World), npc, LivingWorld.Domain.Behavior.ActionType.Sleep, s.Now));
        Assert.Equal(bed, CityVisits.Destination(s.World, npc));
        Assert.Equal(s.World.RestPlaceCatalog.DwellingEfficiency, At(bed));
        Assert.Equal(LivingWorld.Domain.Behavior.ActionType.Sleep, CityVisits.Steer(s.World, Ctx(s.World), npc, LivingWorld.Domain.Behavior.ActionType.Sleep, s.Now));
        Assert.Equal(1, CityVisits.Of(s.World, npc.Id.Value)!.Nights); // uma noite, uma paga
    }

    /// <summary>A primeira pessoa do mundo tem id 0. Dona do prédio, recebe o foro como qualquer dona; "ninguém" é −1.</summary>
    [Fact]
    public void The_person_whose_id_is_zero_is_an_owner_like_any_other()
    {
        var (world, home, _, _, _) = HouseConsentTests.Rented();
        var first = world.FindNpc(new NpcId(0));
        Assert.True(first is { IsAlive: true }, "a premissa é um mundo com a pessoa 0");
        var founder = world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && n.Id != first!.Id && n.City == first.City && Deeds.Grown(world, n) && n.Household is not null).OrderBy(n => n.Id.Value).First();
        var empty = Vacant(world, founder);
        world.Titles!.HomeOf(empty.Id.Value)!.Owner = 0;
        var room = Only(world, founder, empty);
        long before = first!.Wallet.Amount;
        Assert.True(SpareRoom.PayOwner(world, room, 25));
        Assert.Equal(before + 25, first.Wallet.Amount);

        world.Titles.HomeOf(empty.Id.Value)!.Owner = HomeTitle.Commune;
        Assert.False(SpareRoom.PayOwner(world, Only(world, founder, empty), 25)); // a casa da comuna paga à cidade
        Assert.Equal(before + 25, first.Wallet.Amount);
    }

    /// <summary>O prédio parado de quem está preso, ou de quem um jogador conduz, não é ocupado sem ele.</summary>
    [Theory]
    [InlineData("preso")]
    [InlineData("conduzido")]
    public void The_idle_shop_waits_for_an_owner_who_can_answer(string what)
    {
        var (world, clock) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 4);
        clock.Run(world, 48);
        var founder = world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && Deeds.Grown(world, n) && n.Household is not null).OrderBy(n => n.Id.Value).First();
        var building = Vacant(world, founder);
        var owner = world.Npcs.Where(n => n is { IsAlive: true, IsAway: false } && Deeds.Grown(world, n) && n.Household != founder.Household).OrderBy(n => n.Id.Value).First();
        var sample = world.Workplaces.First(w => w.City == founder.City);
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), sample.LocationType, building.Position!.Value, 1, [], new Dictionary<ResourceType, long>(), new Money(0),
            new Dictionary<ResourceType, long>(), founder.City, building.Id, owner.Id, closed: true);
        world.AddWorkplace(shop);
        Assert.Equal((building.Id, owner.Id), Only(world, founder, building) is var free ? (free.Building.Id, free.Owner!.Value) : default);

        long now = world.CurrentDate.TotalHours;
        if (what == "preso") CourtCustody.Put(world, owner, CustodyKind.Sentence, 0, owner.CurrentLocation, now + 2400, now);
        else Assert.True(owner.Incarnate("p1").IsSuccess);
        Assert.NotEqual(building.Id, Find(world, founder)?.Building.Id);
    }

    /// <summary>Uma casa vazia ao lado do fundador, pronta e no nome da comuna.</summary>
    private static Building Vacant(WorldState world, Npc founder)
    {
        var home = world.FindHousehold(founder.Household!.Value)!;
        var like = world.FindBuilding(world.Households.First(h => h.Dwelling is not null).Dwelling!.Value)!;
        var building = new Building(world.NextBuildingIdAndAdvance(), founder.City, like.BuildingTypeId, world.CurrentDate.TotalHours, home.Location, 0, croftCells: 0, shape: like.Shape);
        world.AddBuilding(building);
        if (world.TenureOn) world.Titles!.Homes.Add(new HomeTitle { Building = building.Id.Value, City = founder.City.Value });
        world.TouchBuildings();
        return building;
    }

    /// <summary>O lugar achado quando a casa do fundador está em obra: um prédio de fora.</summary>
    private static SpareRoom.Room? Find(WorldState world, Npc founder)
    {
        world.Ground!.Builds.Add(new BuildWork { Id = 99_999, Kind = BuildKind.Refit, Building = world.FindHousehold(founder.Household!.Value)!.Dwelling!.Value.Value, Household = founder.Household.Value.Value });
        var room = SpareRoom.For(world, founder, 1);
        world.Ground.Builds.RemoveAll(b => b.Id == 99_999);
        return room;
    }

    private static SpareRoom.Room Only(WorldState world, Npc founder, Building expected)
    {
        var room = Find(world, founder);
        Assert.Equal(expected.Id, room?.Building.Id);
        return room!.Value;
    }

    /// <summary>A família que pagou a reforma se mudou no meio da obra: a obra para. Se mudou no dia em que ela acabou, o que ficou pronto é da casa.</summary>
    [Fact]
    public void A_paid_refit_is_not_lost_when_the_family_changes()
    {
        var (world, _, sink) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0 });
        var (building, _, home, _) = Opened(world, seats: 2);
        building.Open = null;
        var other = world.Households.Where(h => h != home && !h.IsEmpty && h.Dwelling is not null && OpenHouseDecision.KeeperOf(world, h) is not null).OrderBy(h => h.Id.Value).First();
        var work = new BuildWork { Id = 77, Kind = BuildKind.Refit, Building = building.Id.Value, Household = home.Id.Value, Fit = new HouseFit { Seats = 2, Floors = 1, MealPrice = 6, Why = "companhia:3" } };
        home.Evict(world.CurrentDate.TotalHours);
        other.MoveIn(building.Id, DwellingCapacity.InteriorCellOf(building, building.Position!.Value));
        int floors = building.Shape?.Floors ?? 0;
        OpenHouseWorks.Finished(world, Ctx(world, sink), work, building, 0);
        var after = world.FindBuilding(building.Id)!;
        Assert.Equal(other.Id.Value, after.Open?.Household);
        if (building.Shape is not null) Assert.Equal(floors + 1, after.Shape!.Value.Floors);
    }

    [Fact]
    public void A_refit_stops_when_the_family_that_pays_for_it_has_moved_away()
    {
        var (world, clock, _) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0 });
        var (building, house, home, keeper) = Opened(world, seats: 2);
        keeper.CreditWallet(new Money(1_000_000));
        (house.Served, house.TurnedAway) = (3, 9);
        Month(world, new Sink());
        Assert.Contains(world.Ground!.Builds, w => w.Building == building.Id.Value);
        home.Evict(world.CurrentDate.TotalHours);
        clock.Run(world, 48);
        Assert.DoesNotContain(world.Ground.Builds, w => w.Building == building.Id.Value && w.Household == home.Id.Value);
    }

    /// <summary>Um irmão adulto que cria os menores pode ir embora: pesa o que ele é e o que sente por eles. Se vai, elas são crianças sós, e a regra delas as acolhe.</summary>
    [Fact]
    public void The_only_adult_may_leave_the_children_and_then_somebody_takes_them_in()
    {
        int left = 0, leftWithLove = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            left += Leaves(seed, affection: 0, out _) ? 1 : 0;
            leftWithLove += Leaves(seed, affection: 100, out _) ? 1 : 0;
        }
        Assert.Equal(0, leftWithLove);
        Assert.True(left > 0, "sem cuidado nem afeto, alguém tem de sair");

        for (ulong seed = 1; ; seed++)
        {
            if (!Leaves(seed, 0, out var scene)) continue;
            var (world, clock, kids) = scene;
            Assert.All(kids, k => Assert.False(Cared(world, k)));
            clock.Run(world, 72);
            Assert.All(kids.Where(k => k.IsAlive), k => Assert.True(Cared(world, k), $"{k.Name} segue só"));
            return;
        }
    }

    /// <summary>Dois anos na casa cheia com a cama do vizinho livre: o irmão mais velho, único adulto, saiu?</summary>
    private static bool Leaves(ulong seed, int affection, out (WorldState World, WorldClock Clock, List<Npc> Kids) scene)
    {
        var (world, clock, sink) = OpenHouseTests.World(seed, r => r with { MonthlyChance = 0, ReachCells = 10_000, CloseMonths = 1000, CrowdPerFloor = 0, LeaveChildrenChance = 1 });
        clock.Run(world, 72); // já há quem trabalhe
        var (_, house, host, _) = Opened(world, seats: 0, beds: 1);
        var family = world.Households.Where(h => h != host && h.Dwelling is not null && h.Members.Count(m => StageOf(world, world.FindNpc(m)!) == LifeStage.Child) >= 1).OrderBy(h => h.Id.Value).First();
        var kids = family.Members.Select(m => world.FindNpc(m)!).Where(n => StageOf(world, n) == LifeStage.Child).ToList();
        foreach (var grown in family.Members.Where(m => kids.All(k => k.Id != m)).ToList()) { world.FindNpc(grown)!.LeaveHousehold(world.CurrentDate); family.RemoveMember(grown); }
        var brother = world.Npcs.Where(n => n.IsAlive && n.Household != host.Id && n.Household is not null && BuildWorks.IsAdult(world, n) && world.HasWork(n)
            && kids.All(k => k.MotherId != n.Id && k.FatherId != n.Id) && world.FindHousehold(n.Household.Value)!.Members.Count > 1).OrderBy(n => n.Id.Value).First();
        world.FindHousehold(brother.Household!.Value)!.RemoveMember(brother.Id);
        brother.LeaveHousehold(world.CurrentDate);
        brother.EndMarriage();
        brother.EndCourtship();
        family.AddMember(brother.Id);
        brother.JoinHousehold(family.Id);
        brother.RewritePersonality(Personality.Create(50, 50, 10, 50, 50, 50, 50, 10, 50, 50).Value!);
        foreach (var npc in world.Npcs) if (npc.Wallet.Amount > 0) npc.TryDebitWallet(npc.Wallet);
        brother.CreditWallet(new Money(5000));
        foreach (var kid in kids)
        {
            var tie = world.GetOrCreateRelationship(new RelationshipKey(brother.Id, kid.Id), world.CurrentDate.TotalHours);
            tie.Shift(RelationshipAxis.Affection, affection - tie.Affection);
        }
        Assert.True(OpenHouseDecision.LeavesChildrenAlone(world, brother, family));
        for (int month = 0; month < 6 && house.Guests.Count == 0; month++)
        {
            Month(world, sink);
            if (house.Guests.Count == 0) world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
        }
        scene = (world, clock, kids);
        return brother.Household != family.Id;
    }

    /// <summary>#192: quem serve numa casa dorme nela; não a troca pela cama alugada enquanto serve.</summary>
    [Fact]
    public void Who_serves_in_a_house_does_not_rent_a_bed_elsewhere()
    {
        var (world, clock, _) = OpenHouseTests.World(rules: r => r with { CrowdPerFloor = 0 });
        clock.Run(world, 72);
        var npc = world.Npcs.Where(n => n.IsAlive && BuildWorks.IsAdult(world, n) && world.HasWork(n) && n.PregnantUntil is null && n.Household is { } h
            && world.FindHousehold(h)!.Members.Any(m => m != n.Id && BuildWorks.IsAdult(world, world.FindNpc(m)!) && world.FindNpc(m)!.MotherId != n.Id && world.FindNpc(m)!.FatherId != n.Id)).OrderBy(n => n.Id.Value).First();
        npc.EndMarriage();
        npc.EndCourtship();
        var home = world.FindHousehold(npc.Household!.Value)!;
        foreach (var id in home.Members.Where(m => world.FindNpc(m) is { } kid && (kid.MotherId == npc.Id || kid.FatherId == npc.Id)).ToList()) { world.FindNpc(id)!.LeaveHousehold(world.CurrentDate); home.RemoveMember(id); }
        Assert.Equal("aperto", OpenHouseDecision.BedNeed(world, world.StreetRules.OpenHouses!, npc, home));
        npc.SetService(new ServiceState(home.Id.Value, 0, 1_000_000, 0));
        Assert.Null(OpenHouseDecision.BedNeed(world, world.StreetRules.OpenHouses!, npc, home));
    }

    /// <summary>#191: com a cozinha do celeiro aberta, a casa guarda a comida da própria família: cinco dias de despensa são sobra em ano normal e não são na carestia.</summary>
    [Fact]
    public void In_a_dearth_the_house_keeps_the_food_of_its_own_family()
    {
        (int Served, long Left) After(bool dearth)
        {
            var (world, _, _) = OpenHouseTests.World();
            var (_, house, home, keeper) = Opened(world, seats: 2);
            var food = new ResourceType(world.EconomyRules.FoodResourceId);
            long now = world.CurrentDate.TotalHours, pantry = home.Members.Count * 5;
            home.Withdraw(food, home.Stock.GetValueOrDefault(food));
            home.Deposit(food, pantry);
            keeper.MoveTo(home.Location, now);
            if (dearth) world.DearthBook.Set(world.Workplaces.First(w => w.City == home.City).Id.Value, 10, now);
            var guest = Bring(world, Outsider(world, home), home);
            var theirs = world.FindHousehold(guest.Household!.Value)!;
            theirs.Withdraw(food, theirs.Stock.GetValueOrDefault(food));
            guest.CreditWallet(new Money(50_000));
            guest.SetHunger(5, now);
            OpenHouses.Serve(world, guest, now);
            return (house.Served, home.Stock.GetValueOrDefault(food) - pantry);
        }
        Assert.Equal((0, 0L), After(dearth: true));
        var (served, taken) = After(dearth: false);
        Assert.Equal(1, served);
        Assert.True(taken < -1, $"{taken}"); // a refeição e o que foi para casa
    }

    /// <summary>O alcance de quem atende é do cenário.</summary>
    [Fact]
    public void How_far_the_host_sees_who_arrives_is_scenario_data()
    {
        int Served(int cells)
        {
            var (world, _, _) = OpenHouseTests.World(rules: r => r with { HostCells = cells });
            var (_, house, home, keeper) = Opened(world, seats: 2);
            home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 100);
            long now = world.CurrentDate.TotalHours;
            foreach (var id in home.Members) world.FindNpc(id)!.MoveTo(new CellCoord(home.Location.X > 60 ? home.Location.X - 30 : home.Location.X + 30, home.Location.Y), now);
            keeper.MoveTo(new CellCoord(home.Location.X > 60 ? home.Location.X - 8 : home.Location.X + 8, home.Location.Y), now);
            var guest = Bring(world, Outsider(world, home), home);
            guest.CreditWallet(new Money(500));
            guest.SetHunger(5, now);
            OpenHouses.Serve(world, guest, now);
            return house.Served;
        }
        Assert.Equal((0, 1), (Served(new OpenHouseRules().HostCells), Served(10)));
    }
}
