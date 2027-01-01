using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Cities.CarBays1418Tests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1433: dois carros andando não passam um por dentro do outro, e ninguém espera para sempre (docs/domain/car-traffic.md). A lataria é medida aqui, sem perguntar ao motor.</summary>
public class CarTraffic1433Tests
{
    private const long Minute = 60_000, Look = 100, MostKb = 16 * 1024;

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static List<(Building Home, Npc Driver)> Cars(WorldState world)
    {
        var city = world.ActiveCities().First();
        return [.. DailyCar.InCity(world, city.Id).Select(c => world.FindBuilding(new(c.Home))!)
            .Select(h => (h, world.AliveNpcIndex.LivingIn(city.Id).FirstOrDefault(n => HomeLife.HomeOf(world, n) == h && n.AgeYears(world.CurrentDate) >= 18 && n.ControllerId is null)!)).Where(c => c.Item2 is not null)];
    }

    /// <summary>Todos os carros da cidade saem quase ao mesmo tempo, cada um para um lugar, e voltam quase ao mesmo tempo.</summary>
    private static List<(Building Home, CarTrip Trip)> Rush(WorldState world, long apartMs)
    {
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var places = world.Workplaces.Where(w => w.Building is not null).ToList();
        var trips = new List<(Building, CarTrip)>();
        int turn = 0;
        foreach (var (home, driver) in Cars(world))
        {
            var to = places[turn % places.Count];
            DailyCar.Depart(world, ctx, driver, turn % 3 == 2 ? null : to, 6 * Minute, Now(world) + 30 * Minute + turn * apartMs, Now(world), []);
            turn++;
            if (home.Edit?.Trip is { } trip) trips.Add((home, trip));
        }

        return trips;
    }

    private static Box? BodyAt(WorldState world, Building home, CarTrip trip, long ms, bool waits = true)
    {
        if (ms < trip.OutMs || ms >= trip.HomeMs) return null;
        if (!waits) trip = trip with { Waits = null, WaitsBack = null };
        long gone = ms - trip.OutMs, left = trip.HomeMs - ms;
        bool going = gone < trip.LegMs(false), coming = left <= trip.LegMs(true);
        if (!going && !coming && trip.Off || trip.Route.Count < 2) return null;
        return CarOn(LineOf(trip), going ? trip.Along(gone, false) : coming ? trip.Along(left, true) : trip.Route.Count - 1, SizeOf(world, home.Id.Value));
    }

    private static List<string> Crossings(WorldState world, List<(Building Home, CarTrip Trip)> trips, bool waits = true)
    {
        var bad = new List<string>();
        for (long ms = trips.Min(t => t.Trip.OutMs), end = trips.Max(t => t.Trip.HomeMs); ms < end; ms += Look)
        {
            var bodies = trips.Select(t => (t.Home, Body: BodyAt(world, t.Home, t.Trip, ms, waits))).Where(t => t.Body is not null).ToList();
            for (int i = 0; i < bodies.Count; i++)
                for (int j = i + 1; j < bodies.Count; j++)
                    if (Cross(bodies[i].Body!.Value, bodies[j].Body!.Value)) bad.Add($"{bodies[i].Home.Id.Value} e {bodies[j].Home.Id.Value} aos {(ms - trips[0].Trip.OutMs) / 1000.0:F1} s (em {bodies[i].Body} e {bodies[j].Body})");
        }

        return bad;
    }

    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void Every_car_of_the_town_leaves_at_once_and_no_two_cross_and_nobody_waits_forever(string id)
    {
        var world = CarBays1418Tests.World(id, edit: SandboxFixtures.WithCrash);
        var trips = Rush(world, 0);
        long most = (long)(CarCrash.RulesOf(world)!.WaitS * 1000);
        var bad = Crossings(world, trips);
        Assert.True(bad.Count == 0, $"{id}, {trips.Count} carros: {string.Join("; ", bad.Take(6))}");
        Assert.True(trips.Count >= Math.Min(4, Cars(world).Count), $"{id}: só {trips.Count} de {Cars(world).Count} saíram");
        foreach (var (home, trip) in trips)
        {
            Assert.All((trip.Waits ?? []).Concat(trip.WaitsBack ?? []), w => Assert.InRange(w.Ms, 1, w.At == 0 ? 10 * most : most));
            Assert.True(trip.OutMs + trip.LegMs(false) < trip.HomeMs - trip.LegMs(true), $"{id}: o carro da casa {home.Id.Value} chega antes de voltar");
        }
    }

    /// <summary>Nenhuma saída refaz a cidade inteira: a primeira de cada tamanho de veículo pedia até 160 MB e parava o mundo. Conta memória pedida, que não muda com a carga da máquina.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    public void No_departure_looks_at_the_whole_town_again(string id)
    {
        var world = CarBays1418Tests.World(id, edit: SandboxFixtures.WithCrash);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var places = world.Workplaces.Where(w => w.Building is not null).ToList();
        int turn = 0;
        var cost = new List<long>();
        foreach (var (home, driver) in Cars(world))
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            DailyCar.Depart(world, ctx, driver, places[turn++ % places.Count], 6 * Minute, Now(world) + 30 * Minute, Now(world), []);
            cost.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 1024);
            if (home.Edit is { } edit) edit.Trip = null;
        }

        Assert.True(cost.Count > 15, $"só {cost.Count} carros");
        Assert.True(cost.Max() <= MostKb, $"KB por saída: {string.Join(" ", cost)}");
    }

    /// <summary>A cidade grande: a mesma terra, com centenas de moradores a mais. A «grande-metropole» do menu não serve, porque a época dela não tem carro.</summary>
    [Fact]
    public void In_a_crowded_city_every_car_leaves_at_once_and_no_two_cross_and_nobody_waits_forever()
    {
        var world = CarBays1418Tests.World("altos-do-varal", edit: node => { SandboxFixtures.WithCrash(node); node["InitialPopulation"] = 400; });
        var (cars, trips) = (Cars(world), Rush(world, 0));
        long most = (long)(CarCrash.RulesOf(world)!.WaitS * 1000);
        string town = $"{world.AliveNpcIndex.Alive.Count} moradores, {world.Buildings.Count()} prédios, {cars.Count} carros, {trips.Count} idas";
        Assert.True(trips.Count >= 40, town);
        var bad = Crossings(world, trips);
        Assert.True(bad.Count == 0, $"{town}: {string.Join("; ", bad.Take(6))}");
        foreach (var (home, trip) in trips)
            Assert.All((trip.Waits ?? []).Concat(trip.WaitsBack ?? []), w => Assert.InRange(w.Ms, 1, w.At == 0 ? 10 * most : most));
    }

    /// <summary>A prova de que a de cima vê o defeito: as mesmas idas, sem as esperas, se atravessam.</summary>
    [Fact]
    public void The_same_trips_without_the_waits_do_cross()
    {
        int crossed = 0;
        foreach (string id in new[] { "sandbox-casal", "campina-do-poente", "altos-do-varal", "bairro-das-horas", "vale-da-brasa" })
        {
            var world = CarBays1418Tests.World(id, edit: SandboxFixtures.WithCrash);
            if (Crossings(world, Rush(world, 0), waits: false).Count > 0) crossed++;
        }

        Assert.True(crossed > 0, "sem as esperas também não há cruzamento: o teste não prova nada");
    }

    /// <summary>Um carro aparece parado no meio da rua: quem vem freia, espera e dá a volta, ou larga o carro e segue a pé. Nunca passa por dentro dele, e a ida acaba.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    public void A_car_left_in_the_street_is_waited_for_and_then_gone_around(string id)
    {
        var world = CarBays1418Tests.World(id, edit: SandboxFixtures.WithCrash);
        var cars = Cars(world);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        CarTrip? trip = null;
        Building? home = null;
        foreach (var (own, driver) in cars)
        {
            foreach (var to in world.Workplaces.Where(w => w.Building is not null))
            {
                DailyCar.Depart(world, ctx, driver, to, 6 * Minute, Now(world) + 12 * Minute, Now(world), []);
                if (own.Edit?.Trip is { Route.Count: > 50 } far) { (trip, home) = (far, own); break; }
                if (own.Edit is { Trip: not null }) own.Edit = null;
            }

            if (trip is not null) break;
        }

        Assert.NotNull(trip);
        var other = cars.First(c => c.Home != home).Home;
        var spot = trip!.Route[trip.Route.Count / 2];
        other.Edit = new HomeEdit { Car = new CarSpot(spot.X, spot.Y) };
        world.CarsStray = null;
        var left = DailyCar.InCity(world, home!.City).Single(c => c.Home == other.Id.Value);
        var parked = CarAt(left.Cell, left.HeadX, SizeOf(world, other.Id.Value));

        var host = new SimulationHost(new WorldHost(world, _clock!));
        host.SetManualDelta(100);
        var service = new PlayerService(new Quiet());
        bool waited = false;
        long stop = trip.HomeMs + 3 * Minute;
        while (home.Edit?.Trip is { Lost: false } now && now.Driver == trip.Driver)
        {
            Assert.True(Now(world) < stop, $"{id}: a ida não acaba");
            waited |= now.Waits is not null || now.WaitsBack is not null || now.Line != trip.Line;
            Assert.False(BodyAt(world, home, now, Now(world)) is { } body && Cross(body, parked), $"{id}: passou por dentro do carro parado");
            host.Cycle(service);
        }

        Assert.True(waited, $"{id}: não freou");
    }

    private sealed class Told : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public string[] Crash => Events.Single(e => e.Kind == WorldEventKind.VehicleCrashed).Payload.Split('|');
    }

    /// <summary>A batida marca os dois lados: os dois carros se amassam e quem dirigia cada um se fere.</summary>
    [Fact]
    public void Two_cars_that_meet_are_both_dented_and_both_drivers_hurt()
    {
        var world = CarBays1418Tests.World("campina-do-poente", edit: SandboxFixtures.WithCrash);
        var trips = Rush(world, 0);
        var ((one, first), (two, second)) = (trips[0], trips[1]);
        var (driver, hit) = (world.FindNpc(new(first.Driver))!, world.FindNpc(new(second.Driver))!);
        var (mine, theirs) = (driver.Health, hit.Health);
        var told = new Told();
        CarCrash.Into(world, new TickContext(world, world.Rng, world.Scheduler, told), one, driver, two, first.Route[0], first.Route[1], 14);
        Assert.Equal("vehicle", told.Crash[4]);
        Assert.True(one.Vehicle!.DamagePm > 0 && two.Vehicle!.DamagePm > 0, "os dois amassados");
        Assert.True(driver.Health < mine && hit.Health < theirs, $"quem bateu {mine}→{driver.Health}, o outro {theirs}→{hit.Health}");
    }

    /// <summary>A árvore perde madeira e a cerca vira dano, e conta, da casa dona do quintal; o carro também se amassa.</summary>
    [Theory]
    [InlineData("tree")]
    [InlineData("fence")]
    public void What_stands_beside_the_road_is_damaged_too(string what)
    {
        var world = CarBays1418Tests.World("campina-do-poente", edit: SandboxFixtures.WithCrash);
        var (home, driver) = Cars(world)[0];
        CellCoord? at = null;
        for (int i = 0; at is null && i < world.Map.Width * world.Map.Height; i++)
        {
            var cell = new CellCoord(i % world.Map.Width, i / world.Map.Width);
            if (DailyCar.InCity(world, home.City).Any(c => Math.Max(Math.Abs(c.Cell.X - cell.X), Math.Abs(c.Cell.Y - cell.Y)) <= 3)) continue;
            if (what == "tree" ? PlayerNature.TreeAt(world, cell) is not null : LivingWorld.Simulation.Cities.Streets.StreetRoutes.YardOwnerAt(world, cell) is { } id && id != home.Id.Value) at = cell;
        }

        Assert.NotNull(at);
        long wood = PlayerNature.Left(world, at.Value, Now(world));
        var owner = what == "fence" ? world.FindBuilding(new(LivingWorld.Simulation.Cities.Streets.StreetRoutes.YardOwnerAt(world, at.Value)!.Value)) : null;
        int before = owner?.DamagePm ?? 0;
        var told = new Told();
        CarCrash.Hit(world, new TickContext(world, world.Rng, world.Scheduler, told), home, driver, new CellCoord(at.Value.X - 1, at.Value.Y), at.Value, 14, byPlayer: false);
        Assert.Equal(what, told.Crash[4]);
        Assert.True(home.Vehicle!.DamagePm > 0, "o carro amassa");
        if (owner is null) Assert.True(PlayerNature.Left(world, at.Value, Now(world)) < wood, "a árvore perde madeira");
        else Assert.True(owner.DamagePm > before, "a casa da cerca fica com o dano");
    }

    [Fact]
    public void The_waits_stop_the_car_at_the_point_and_nowhere_else()
    {
        var trip = new CarTrip(1, 1000, 100_000, 100, 0, 0, [.. Enumerable.Range(0, 11).Select(i => new CellCoord(i, 0))], false) { Waits = [new CarWait(3, 500), new CarWait(6, 200)], WaitsBack = [new CarWait(2, 1000)] };
        Assert.Equal((1700L, 2000L), (trip.LegMs(false), trip.LegMs(true)));
        Assert.Equal(new double[] { 0, 2.5, 3, 3, 3, 4, 6, 6, 10 }, new long[] { 0, 250, 300, 600, 800, 900, 1100, 1300, 1700 }.Select(ms => trip.Along(ms, false)).ToArray());
        for (int i = 0; i <= 10; i++) Assert.Equal(((double)i, (double)i), (trip.Along(trip.ArriveMs(i, false), false), trip.Along(trip.LeaveMs(i, true), true)));
    }

    private sealed class Quiet : IWorldEventSink { public void Record(WorldEvent evt) { } }
}
