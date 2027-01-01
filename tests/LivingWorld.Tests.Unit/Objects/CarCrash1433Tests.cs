using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1433: a batida do veículo da casa amassa, fere, custa e vira história (docs/domain/vehicle-crash.md).</summary>
public class CarCrash1433Tests
{
    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    /// <summary>A Marina sai para o passeio com o carro da casa, e o relógio anda até ele estar no meio da rua.</summary>
    private static (Run Run, Building Home, CarTrip Trip, int Cell) OnTheRoad()
    {
        var run = Couple(body: false, 18, 275, SandboxFixtures.WithCrash);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        var item = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "day-trip");
        var home = HomeLife.HomeOf(world, marina)!;
        long stop = Now(world) + 30 * WorldMillis.PerHour;
        while (!(home.Edit?.Trip is null && marina.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, marina) && CriticalNeeds.AtHomeNow(world, marina)
            && PastimeOuting.Start(world, Ctx(world), marina, item, 0, world.Rng.OneShot("t"), Now(world))))
        {
            Assert.True(Now(world) < stop, "ninguém saiu de carro");
            run.Host.Cycle(run.Service);
        }

        var trip = home.Edit!.Trip!;
        int cell = trip.Route.Count / 2;
        while (Now(world) < trip.OutMs + cell * trip.CellMs) run.Host.Cycle(run.Service);
        return (run, home, home.Edit.Trip!, cell);
    }

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>Bate na célula dada; devolve o que o evento conta.</summary>
    private static string[] Crash(WorldState world, Building home, CarTrip trip, int cell)
    {
        var log = new Log();
        CarCrash.OnEvent(world, new TickContext(world, world.Rng, world.Scheduler, log), home, trip.OutMs, cell);
        return log.Events.Single(e => e.Kind == WorldEventKind.VehicleCrashed).Payload.Split('|');
    }

    [Fact]
    public void A_crash_dents_the_car_and_becomes_an_event()
    {
        var (run, home, trip, cell) = OnTheRoad();
        var told = Crash(run.World, home, trip, cell);
        Assert.InRange(home.Vehicle!.DamagePm ?? 0, 1, 1000);
        Assert.Equal(10, told.Length);
        Assert.Equal(run.Marina.Id.Value.ToString(), told[0]);
        Assert.InRange(CarCrash.Pace(run.World, home), 0.5, 0.9999);
    }

    [Fact]
    public void The_event_of_another_trip_does_nothing()
    {
        var (run, home, trip, cell) = OnTheRoad();
        CarCrash.OnEvent(run.World, Ctx(run.World), home, trip.OutMs - 1, cell);
        Assert.Null(home.Vehicle?.DamagePm);
    }

    [Fact]
    public void A_broken_car_stays_in_the_street_until_the_house_mends_it()
    {
        var (run, home, trip, cell) = OnTheRoad();
        var world = run.World;
        home.Vehicle = (home.Vehicle ?? new OwnedVehicle("sedan", "5b7fa6", 0)) with { DamagePm = 599 };
        CarCrash.OnEvent(world, Ctx(world), home, trip.OutMs, cell);
        Assert.NotNull(CarCrash.Stuck(world, home));
        Assert.True(home.Edit!.Trip is { Lost: true }, "o carro devia ficar onde bateu");

        CarCrash.Hourly(world, Ctx(world), Now(world));
        Assert.NotNull(home.Vehicle!.MendMs);
        long before = home.Vehicle.MendMs!.Value;
        CarCrash.Hourly(world, Ctx(world), before - 1);
        Assert.NotNull(CarCrash.Stuck(world, home));
        var copy = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(home.Vehicle, copy.FindBuilding(home.Id)!.Vehicle); // gravado no meio do conserto
        CarCrash.Hourly(world, Ctx(world), before);
        Assert.Null(CarCrash.Stuck(world, home));
    }

    /// <summary>Sem o bloco <c>crash</c> (todo cenário de hoje) nada bate: nem com a batida forçada no meio da rua, e a casa não gasta nada com isso nem com combustível.</summary>
    [Fact]
    public void Without_the_block_nothing_crashes_dents_or_costs()
    {
        var world = CarBays1418Tests.World("campina-do-poente");
        Assert.Null(CarCrash.RulesOf(world));
        Assert.True(HomeFreight.HaulOf(world)!.Fleet.Count > 1);
        var log = new Log();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, log);
        var place = world.Workplaces.First(w => w.Building is not null);
        int left = 0;
        foreach (var car in DailyCar.InCity(world, world.ActiveCities().First().Id).ToList())
        {
            var home = world.FindBuilding(new(car.Home))!;
            if (world.AliveNpcIndex.Alive.FirstOrDefault(n => HomeLife.HomeOf(world, n) == home && n.AgeYears(world.CurrentDate) >= 18 && n.ControllerId is null) is not { } driver) continue;
            long coins = world.FindHousehold(driver.Household!.Value)!.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount);
            DailyCar.Depart(world, ctx, driver, place, 6 * 60_000, Now(world) + 30 * 60_000, Now(world), []);
            if (home.Edit?.Trip is not { } trip) continue;
            left++;
            Assert.True(trip.Waits is null or [], "ninguém espera por outro carro");
            CarCrash.OnEvent(world, ctx, home, trip.OutMs, trip.Route.Count / 2);
            CarCrash.Hit(world, ctx, home, driver, trip.Route[0], trip.Route[0], 12, byPlayer: false);
            CarCrash.Hourly(world, ctx, Now(world));
            Assert.Null(home.Vehicle!.DamagePm);
            Assert.Null(Vehicles.Dry(world, home, driver.Household!.Value.Value));
            Assert.Equal(coins, world.FindHousehold(driver.Household!.Value)!.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount));
        }

        Assert.True(left >= 5, $"só {left} saíram");
        Assert.DoesNotContain(log.Events, e => e.Kind is WorldEventKind.VehicleCrashed or WorldEventKind.VehicleMended);
        Assert.DoesNotContain(world.Careers?.Bills ?? [], b => b.Bill == "combustivel");
    }

    /// <summary>O conserto pago vale: a batida do meio dele só deixa o amassado novo.</summary>
    [Fact]
    public void A_second_crash_does_not_throw_away_the_mending_already_paid()
    {
        var (run, home, trip, cell) = OnTheRoad();
        var world = run.World;
        home.Vehicle = (home.Vehicle ?? new OwnedVehicle("sedan", "5b7fa6", 0)) with { DamagePm = 400, MendMs = Now(world) + WorldMillis.PerHour, MendTo = 0 };
        long done = home.Vehicle.MendMs!.Value;
        CarCrash.OnEvent(world, Ctx(world), home, trip.OutMs, cell);
        int fresh = home.Vehicle!.DamagePm!.Value - 400;
        Assert.True(fresh > 0);
        Assert.Equal((done, fresh), (home.Vehicle.MendMs, home.Vehicle.MendTo));
        CarCrash.Hourly(world, Ctx(world), done);
        Assert.Equal((fresh, null), (home.Vehicle!.DamagePm, home.Vehicle.MendMs));
    }

    /// <summary>Quem está dentro de um veículo não é pedestre, nem dirigindo nem de carona.</summary>
    [Theory]
    [InlineData(HomeFreight.DriveAction)]
    [InlineData(HomeHaulTrip.RideAction)]
    public void Who_is_inside_a_car_is_not_run_over(string action)
    {
        var (run, home, trip, cell) = OnTheRoad();
        var (world, marcos) = (run.World, run.World.Npcs.Single(n => n.Name == "Marcos"));
        Put(world, marcos, trip.Route[cell]);
        Assert.Equal(marcos.Id, CarCrash.Walker(world, run.Marina, trip.Route[cell])!.Id);
        marcos.SetBodyTask(new BodyTask(action, Now(world), Now(world) + WorldMillis.PerHour) { Building = home.Id.Value, LastMs = Now(world) });
        Assert.NotEqual(marcos.Id, CarCrash.Walker(world, run.Marina, trip.Route[cell])?.Id);
    }

    /// <summary>Matar alguém com o veículo é homicídio sem querer: o caso diz que foi ao volante e a família guarda mágoa, na hora ou quando souber.</summary>
    [Fact]
    public void Killing_someone_with_the_car_has_consequences()
    {
        var (run, home, trip, cell) = OnTheRoad();
        var (world, marcos) = (run.World, run.World.Npcs.Single(n => n.Name == "Marcos"));
        Assert.True(world.CrimeOn);
        world.UsePlayers(world.Players with { Impact = new LivingWorld.Domain.Population.BodyImpactRules().ForNewWorld() }); // como na Campina: quem é atingido é lançado e se fere (`Couple` zera a regra)
        if (CareerWork.IsAway(world, marcos)) CareerWork.Return(world, Ctx(world), marcos, Now(world)); // sai do turno: está na rua
        Put(world, marcos, trip.Route[cell]);
        Assert.True(LivingWorld.Simulation.Players.Impacts.CanBeMoved(world, marcos));
        marcos.SetHealth(2);
        var log = new Log();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, log);
        var kin = LivingWorld.Simulation.Crime.Violence.KinOf(world, marcos);
        Assert.NotEmpty(kin);
        CarCrash.Hit(world, ctx, home, run.Marina, trip.Route[cell - 1], trip.Route[cell], 12, byPlayer: false);
        LivingWorld.Simulation.Players.Impacts.CutShort(world, ctx, marcos); // ele foi lançado: o ferimento vem quando cai
        Assert.False(marcos.IsAlive);
        Assert.Equal($"{marcos.Id.Value}|{CarCrash.Motive}", log.Events.Single(e => e.Kind == WorldEventKind.Homicide).Payload);
        long marina = run.Marina.Id.Value;
        Assert.All(kin, k => Assert.True(world.Crime!.GrudgeOf(k.Id.Value, marina) is not null || world.DeathNews?.Of(marcos.Id.Value)?.Waiting.Exists(w => w.Id == k.Id.Value && w.Killer == marina) == true, k.Name));
        Assert.All(world.Crime!.Cases.Where(c => c.Victim == marcos.Id.Value), c => Assert.Equal(CarCrash.Motive, c.Motive));
    }

    /// <summary>O jogador que mora sozinho com o carro quebrado acha o conserto na roda, e a ordem começa o conserto.</summary>
    [Fact]
    public void The_player_is_offered_the_repair_of_a_broken_car()
    {
        var run = Couple(body: true, 10, 275, SandboxFixtures.WithCrash);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeLife.HomeOf(world, marina)!;
        bool Offered() => PlayerInteractions.Offers(world, marina).Any(o => o.Kind == PlayerInteractions.FreightKind && o.Uses!.Any(u => u.Id == "drive:repair"));
        Assert.False(Offered()); // inteiro
        home.Vehicle = (home.Vehicle ?? new OwnedVehicle("sedan", "5b7fa6", 0)) with { DamagePm = 800 };
        Assert.True(Offered());
        Assert.True(HomeCommands.Apply(world, Ctx(world), marina, home.Id.Value, "drive:repair").IsSuccess);
        Assert.NotNull(home.Vehicle!.MendMs);
        Assert.False(Offered()); // já no conserto
    }

    /// <summary>O nome do carro único de antes vale em qualquer mundo, com frota ou sem; outro nome, só se a frota o tem.</summary>
    [Fact]
    public void The_old_name_of_the_car_is_always_accepted()
    {
        var bare = Couple(body: false, edit: root => root["Home"] = null).World;
        Assert.Null(Vehicles.Unknown(bare, "car"));
        var world = Couple(body: false, edit: SandboxFixtures.WithCrash).World;
        Assert.Null(Vehicles.Unknown(world, "car"));
        Assert.NotNull(Vehicles.Unknown(world, "submarino"));
    }

    private static void Put(WorldState world, Npc npc, LivingWorld.Domain.Geography.CellCoord cell)
    {
        npc.SetBodyTask(null);
        npc.ExitBuilding();
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Idle, Now(world));
        PlayerCommands.WakeNow(world, npc);
    }

    [Fact]
    public void Real_causes_raise_the_odds()
    {
        var (run, _, _, _) = OnTheRoad();
        var rules = CarCrash.RulesOf(run.World)!;
        long day = Now(run.World) / (24 * WorldMillis.PerHour) * 24 * WorldMillis.PerHour;
        var noon = CarCrash.Odds(run.World, rules, run.Marina, 0, day + 12 * WorldMillis.PerHour);
        var night = CarCrash.Odds(run.World, rules, run.Marina, 0, day + 23 * WorldMillis.PerHour);
        Assert.True(night.Chance > noon.Chance);
        var novice = CarCrash.Odds(run.World, rules, run.Marina, (int)run.Marina.AgeYears(run.World.CurrentDate), day + 12 * WorldMillis.PerHour);
        Assert.Equal(noon.Chance * rules.Novice, novice.Chance, 9);
        Assert.True(noon.Chance < 0.01, "bater é raro");
    }

    [Fact]
    public void The_same_world_crashes_the_same_way()
    {
        string Once()
        {
            var (run, home, trip, cell) = OnTheRoad();
            return string.Join('|', Crash(run.World, home, trip, cell)) + home.Vehicle;
        }

        Assert.Equal(Once(), Once());
    }

    [Fact]
    public void A_whole_car_drives_and_the_loader_refuses_bad_numbers()
    {
        var (run, home, _, _) = OnTheRoad();
        var haul = HomeFreight.HaulOf(run.World)!;
        Assert.NotNull(VehicleLoader.Error(haul.Crash! with { BrokenPm = 1 }));
        Assert.Null(VehicleLoader.Error(haul.Crash!));
        Assert.Null(CarCrash.Stuck(run.World, home));
        Assert.Equal(1, CarCrash.Pace(run.World, home));
    }
}
