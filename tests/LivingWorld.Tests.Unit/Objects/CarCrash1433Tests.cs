using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1433: a batida do veículo da casa amassa, fere, custa e vira história (docs/domain/vehicle-crash.md).</summary>
public class CarCrash1433Tests
{
    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    /// <summary>A Marina sai para o passeio com o carro da casa, e o relógio anda até ele estar no meio da rua.</summary>
    private static (Run Run, Building Home, CarTrip Trip, int Cell) OnTheRoad()
    {
        var run = Couple(body: false, 18, 275);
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
        home.Vehicle = (home.Vehicle ?? new OwnedVehicle("car", "5b7fa6", 0)) with { DamagePm = 599 };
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
