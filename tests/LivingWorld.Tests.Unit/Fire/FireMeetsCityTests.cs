using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Crafts;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Visits;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Wildlife;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: a casa que queima e que esfria encontra a cidade viva (#186, #204, #218): a casa aberta, a cama paga, a técnica da parede e a visita.</summary>
public sealed class FireMeetsCityTests
{
    private static readonly FireRules Alone = FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, HelpWill = 0, HelpWillAltruism = 0 };

    private static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    /// <summary>A vila do menu com o fogo ligado, uma casa aberta com mesa e duas camas, e alguém que alugou uma delas.</summary>
    private static (WorldState World, WorldClock Clock, OpenHouseTests.Sink Sink, Building Building, Household Home, Household Lodger, Npc Guest) Pension()
    {
        var (world, clock, sink) = OpenHouseTests.World(rules: r => r with { MonthlyChance = 0, ReachCells = 10_000 });
        world.UseFire(Alone);
        clock.Run(world, 27);
        var (building, house, home, _) = OpenHouseTests.Opened(world, seats: 4, beds: 2);
        var guest = OpenHouseTests.Outsider(world, home);
        var before = world.FindHousehold(guest.Household!.Value)!;
        before.RemoveMember(guest.Id);
        guest.LeaveHousehold(world.CurrentDate);
        var alone = new Household(world.NextHouseholdIdAndAdvance(), before.Location, guest.Id, [guest.Id], new Dictionary<ResourceType, long>(), city: guest.City);
        world.AddHousehold(alone);
        guest.JoinHousehold(alone.Id);
        alone.Evict(world.CurrentDate.TotalHours);
        guest.CreditWallet(new Money(10_000));
        OpenHouseTests.Month(world, sink);
        Assert.Contains(alone.Id.Value, house.Guests);
        return (world, clock, sink, building, home, alone, guest);
    }

    private static void BurnDown(WorldState world, WorldClock clock, Building building, IWorldEventSink sink)
    {
        Fires.IgniteBuilding(world, Ctx(world, sink), "cozinha", building, 900);
        for (int h = 0; h < 24 && world.Fire!.Burning; h++) clock.Run(world, 1);
        Assert.False(world.Fire!.Burning);
    }

    [Fact]
    public void An_open_house_in_flames_serves_nobody_and_closes_when_it_is_lost()
    {
        var (world, clock, sink, building, home, lodger, _) = Pension();
        var far = OpenHouseTests.Adults(world, home).Count > 0 ? world.Npcs.First(n => n.IsAlive && n.Household != home.Id && n.Household != lodger.Id && BuildWorks.IsAdult(world, n)) : null;
        far!.CreditWallet(new Money(10_000));
        long distance = world.StreetRules.OpenHouses!.LodgeCells + 1;
        Assert.NotNull(OpenHouses.TableNear(world, far, home.Location));
        Assert.True(OpenHouses.TableAt(world, home.Location, 0));
        Assert.NotNull(OpenHouses.BedFor(world, far, distance, long.MaxValue));

        Fires.IgniteBuilding(world, Ctx(world, sink), "cozinha", building, 900);
        Assert.Null(OpenHouses.TableNear(world, far, home.Location));
        Assert.False(OpenHouses.TableAt(world, home.Location, 0));
        Assert.Null(OpenHouses.BedFor(world, far, distance, long.MaxValue));

        for (int h = 0; h < 24 && world.Fire!.Burning; h++) clock.Run(world, 1);
        Assert.Null(building.Open);
        Assert.Empty(OpenHouses.Of(world));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.HouseClosed && e.Payload.StartsWith($"{building.Id.Value}|{home.Id.Value}|fogo|", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.BedLeft && e.Payload == $"{lodger.Id.Value}|{building.Id.Value}|fogo");
        Assert.NotEqual(building.Id, lodger.Dwelling);
        Assert.DoesNotContain(world.Fire!.Displaced, d => d.Household == lodger.Id.Value); // alugava uma cama: a obra não é a volta dele
        Assert.Contains(world.Fire.Displaced, d => d.Household == home.Id.Value);
    }

    [Fact]
    public void The_paid_bed_the_fire_took_is_not_offered_again()
    {
        var (world, clock, sink, building, _, lodger, guest) = Pension();
        world.MoveHousehold(lodger, lodger.Dwelling!.Value, lodger.Location);
        var at = building.Position!.Value;
        var home = new CellCoord(at.X < world.Map.Width / 2 ? world.Map.Width - 1 : 0, at.Y); // a casa dele, longe dali
        guest.ExitBuilding();
        guest.MoveTo(at, world.CurrentDate.TotalHours);
        guest.SetPaidNight(new PaidNight(building.Id.Value, world.CurrentDate.TotalMilliseconds + 8 * WorldMillis.PerHour));
        Assert.True(GuestLodging.FindRoom(world, guest, home) is { Paid: true });

        Fires.IgniteBuilding(world, Ctx(world, sink), "cozinha", building, 900);
        Assert.Null(GuestLodging.FindRoom(world, guest, home));
        for (int h = 0; h < 24 && world.Fire!.Burning; h++) clock.Run(world, 1);
        Assert.NotNull(building.UnderWork);
        guest.SetPaidNight(new PaidNight(building.Id.Value, world.CurrentDate.TotalMilliseconds + 8 * WorldMillis.PerHour));
        Assert.Null(GuestLodging.FindRoom(world, guest, home)); // nem no canteiro da casa que se ergue de novo
    }

    [Fact]
    public void The_technique_goes_with_the_house_and_the_new_one_is_built_with_what_the_town_knows()
    {
        var (world, clock, sink, building, home, _, _) = Pension();
        var rules = world.StreetRules.Crafts!;
        var part = rules.Parts.Single(p => p.Look == "wall");
        var city = world.FindCity(building.City)!;
        building.Fabric = new BuildingFabric();
        foreach (var old in rules.Parts) building.Fabric.Set(new FabricPart { Part = old.Key, Level = 1, Tech = "velha", DoneTick = 0 });
        world.TouchBuildings();
        int axis = Enumerable.Range(0, world.PavingRules.AxisMax + 1).First(a => BuildingCraft.LevelOf(rules, a, world.PavingRules.AxisMax) == 1);
        world.AddTechnology(new Technology(world.AliveNpcIndex.Alive[0].Culture, BuildingCraft.CategoryOf(part), new TechnologyVector([0, axis, 0]), 0, city.Id, null, [city.Id]));
        foreach (var adult in OpenHouseTests.Adults(world, home)) adult.CreditWallet(new Money(100_000));

        // a reforma em curso ali dentro também acaba
        var refit = BuildWorks.OpenInside(world, Ctx(world, sink), city, building, home.Location, home.Id.Value, home.Head.Value, 100, 2, new HouseFit { Part = part.Key, Level = 1, Tech = "x" }, "teste");
        BurnDown(world, clock, building, sink);
        Assert.Null(building.Fabric);
        Assert.DoesNotContain(refit, world.Ground!.Builds);

        var work = Assert.Single(world.Ground.Builds, w => w.Building == building.Id.Value);
        var chosen = BuildingCraftWorks.ForNewHouse(world, city, building.Position!.Value, home.Members.Count, 1_000_000).Parts;
        Assert.Equal(chosen.Select(p => p.Part), (work.Fabric ?? []).Select(p => p.Part));
        Assert.All(work.Fabric ?? [], p => Assert.NotEqual("velha", p.Tech));
    }

    /// <summary>A parede e o telhado de técnica seguram o frio: a casa pede menos lenha, e sem lenha nenhuma esfria menos.</summary>
    [Fact]
    public void A_well_built_house_needs_less_wood_and_gets_less_cold_without_it()
    {
        (int Need, int Chill) Winter(bool built)
        {
            var (world, _, _) = OpenHouseTests.World();
            world.UseHearth(HearthRules.Default, new HearthLedger());
            var home = world.Households.Where(h => h.Dwelling is not null && !h.IsEmpty).OrderBy(h => h.Id.Value).First();
            var house = world.FindBuilding(home.Dwelling!.Value)!;
            if (built)
            {
                house.Fabric = new BuildingFabric();
                foreach (var part in world.StreetRules.Crafts!.Parts) house.Fabric.Set(new FabricPart { Part = part.Key, Level = 1, Tech = "0", DoneTick = world.CurrentDate.TotalHours });
            }
            var fuel = new ResourceType(HearthRules.Default.FuelResourceId);
            if (home.Stock.GetValueOrDefault(fuel) is > 0 and var units) home.Withdraw(fuel, units);
            foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet);
            foreach (var region in world.Weather!.Regions) (region.MeanCenti, region.SnowMm) = (-900, 10_000); // neve funda: ninguém vai à mata
            new HearthSystem().Tick(world, Ctx(world));
            return (HearthSystem.NeedMilli(world, HearthRules.Default, home, -5), world.Hearth!.House(home.Id.Value)!.ChillCenti);
        }

        var (need, chill) = Winter(built: false);
        var (less, warmer) = Winter(built: true);
        Assert.True(less > 0 && less < need, $"lenha: {less} de {need}");
        Assert.True(warmer > 0 && warmer < chill, $"frio dentro: {warmer} de {chill}");
        Assert.Equal(less / (double)need, warmer / (double)chill, 1); // a mesma parte do frio fica do lado de fora
    }

    /// <summary>Quem está de visita noutra cidade não cata lenha nem caça para a casa, e o frio dela não é o que ele sente.</summary>
    [Fact]
    public void Who_visits_another_town_is_not_sent_to_the_woods_of_home()
    {
        var s = CityVisitTests.Set();
        CityVisitTests.Free(s, money: 0);
        var world = s.World;
        world.UseHearth(HearthRules.Default, new HearthLedger());
        var hunting = WildlifeRules.Default.Hunting;
        var adults = OpenHouseTests.Adults(world, s.Family);
        foreach (var other in adults.Skip(1)) world.AddInfection(new LivingWorld.Domain.Health.Infection(other.Id, 1, s.Now + 500) { Symptomatic = true, Bedridden = true });
        var npc = adults[0];
        Assert.Equal(npc, HuntingSystem.Hunter(world, hunting, s.Family, hungry: true));

        var house = world.Hearth!.HouseOrNew(s.Family.Id.Value);
        house.ChillCenti = 900;
        Assert.NotNull(HearthNow.FeltHouse(world, npc));
        (world.Ground!.Visits ??= new VisitLedger()).Put(new CityVisit(npc.Id.Value, s.Hamlet.Id.Value, s.Town.Id.Value, VisitPhase.There, s.Town.Location.X, s.Town.Location.Y, s.Now, s.Now, s.Now + 48, 1_000));
        Assert.Null(HearthNow.FeltHouse(world, npc));
        Assert.Null(HuntingSystem.Hunter(world, hunting, s.Family, hungry: true));

        if (s.Family.Stock.GetValueOrDefault(new ResourceType(HearthRules.Default.FuelResourceId)) is > 0 and var units) s.Family.Withdraw(new ResourceType(HearthRules.Default.FuelResourceId), units);
        foreach (var region in world.Weather!.Regions) (region.MeanCenti, region.SnowMm, region.Storm) = (0, 0, false);
        new HearthSystem().Tick(world, Ctx(world));
        Assert.Equal(-1, world.Hearth.House(s.Family.Id.Value)!.GatherDay);
        world.Ground.Visits.Now.Clear();
        world.CurrentDate = world.CurrentDate.AddHours(24);
        new HearthSystem().Tick(world, Ctx(world));
        Assert.Equal(npc.Id.Value, world.Hearth.House(s.Family.Id.Value)!.Gatherer); // em casa, é ele quem vai
    }

    /// <summary>No dia de folga gelado, sem roupa que aguente, a viagem de passeio fica para outro dia.</summary>
    [Fact]
    public void Nobody_sets_out_to_see_another_town_on_a_day_too_cold_to_go_out()
    {
        int Leaving(int meanCenti)
        {
            int gone = 0;
            for (int day = 0; day < 14; day++)
            {
                var s = CityVisitTests.Set(tune: r => r with { ThinkEveryDays = 1 });
                CityVisitTests.Free(s);
                s.World.UseHearth(HearthRules.Default, new HearthLedger());
                s.World.CurrentDate = s.World.CurrentDate.AddHours(24 * day + 10);
                foreach (var region in s.World.Weather!.Regions) region.MeanCenti = meanCenti;
                foreach (var other in s.World.Npcs.Where(n => n.IsAlive && n.City == s.Town.Id).OrderBy(n => n.Id.Value).Take(8).ToList())
                    foreach (var me in s.Family.Members) s.World.GetOrCreateRelationship(new RelationshipKey(me, other.Id), s.Now);
                if (OpenHouseTests.Adults(s.World, s.Family).Any(n => CityVisits.WantsToGo(s.World, n, s.World.CurrentDate.TotalHours))) gone++;
            }
            return gone;
        }

        int mild = Leaving(1800), freezing = Leaving(-3000);
        Assert.True(mild > 0, "no dia ameno alguém vai");
        Assert.True(freezing < mild, $"com −30 °C foram {freezing}, com 18 °C {mild}");
    }

    /// <summary>Quem só tem o abrigo também procura uma cama para alugar.</summary>
    [Fact]
    public void Who_lives_in_a_shelter_still_looks_for_a_bed()
    {
        var (world, _, _, _, _, lodger, guest) = Pension();
        lodger.Evict(world.CurrentDate.TotalHours);
        var rules = world.StreetRules.OpenHouses!;
        Assert.Equal("sem-teto", OpenHouseDecision.BedNeed(world, rules, guest, lodger));
        lodger.TakeShelter(lodger.Location, world.CurrentDate.TotalHours);
        Assert.False(lodger.IsHomeless);
        Assert.Equal("sem-teto", OpenHouseDecision.BedNeed(world, rules, guest, lodger));
    }
}
