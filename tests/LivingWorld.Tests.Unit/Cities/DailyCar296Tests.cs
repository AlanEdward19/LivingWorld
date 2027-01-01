using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#296: o carro da casa no dia a dia: sai e volta por decisão do motor, com quem dirige à vista na rota, e quem ficou não usa o carro que não está lá.</summary>
public class DailyCar296Tests
{
    private const long Minute = 60_000, Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Building HomeOf(WorldState world, Npc npc) => HomeLife.HomeOf(world, npc)!;

    private static LivingScopeState CityOf(WorldState world) =>
        LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().Single().Id.ToString()));

    private static void Until(Run run, Func<bool> done, int hours = 30)
    {
        long stop = Now(run.World) + hours * Hour;
        while (!done())
        {
            Assert.True(Now(run.World) < stop, "não aconteceu no prazo");
            run.Host.Cycle(run.Service);
        }
    }

    /// <summary>O passeio de carro da pessoa, no primeiro momento livre dela em casa.</summary>
    private static void Drive(Run run, Npc npc)
    {
        var world = run.World;
        var item = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "day-trip");
        Until(run, () => HomeOf(world, npc).Edit?.Trip is null && npc.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, npc) && CriticalNeeds.AtHomeNow(world, npc)
            && PastimeOuting.Start(world, Ctx(world), npc, item, 0, world.Rng.OneShot("t"), Now(world)));
        Assert.Equal(npc.Id.Value, HomeOf(world, npc).Edit!.Trip!.Driver);
    }

    /// <summary>A Marina, à toa em casa às <paramref name="hour"/>, sai para o passeio de carro (40 min a pé).</summary>
    private static (Run Run, Building Home, CarTrip Trip) Out(int hour = 18)
    {
        var run = Couple(body: false, hour, 275);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        Drive(run, marina);
        var home = HomeOf(world, marina);
        return (run, home, home.Edit!.Trip!);
    }

    // ------------------------------------------------------------------------------------------------ o aceite

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_the_engine_takes_the_car_out_and_brings_it_back_and_nobody_else_uses_it_meanwhile(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var trips = new Dictionary<(long Home, long Out), CarTrip>();
        var kinds = new HashSet<string>();
        int couple = 0, walked = 0;
        long street = 0;
        Live(run, 14, world =>
        {
            long now = Now(world);
            foreach (var home in world.Buildings)
            {
                if (home.Edit?.Trip is not { } trip) continue;
                Assert.True(now < trip.HomeMs + Minute + (trip.Foot?.Count ?? 0) * trip.FootCellMs, "o carro voltou na hora, e quem dirigia ao posto");
                var driver = world.FindNpc(new NpcId(trip.Driver))!;
                Assert.True(CareerWork.IsAway(world, driver), $"{driver.Name} dirige e não está fora");
                if (trips.TryAdd((home.Id.Value, trip.OutMs), trip))
                {
                    kinds.Add(CareerWork.ErrandOf(world, driver)?.Kind ?? "shift");
                    if (home.Id == HomeOf(world, run.Marina).Id) couple++;
                }

                Assert.Null(HomeFreight.DriverOf(world, home)); // ninguém busca móvel com ele
                foreach (var id in world.FindHousehold(driver.Household!.Value)!.Members)
                {
                    if (id == driver.Id || world.FindNpc(id) is not { IsAlive: true } other) continue;
                    Assert.False(DailyCar.Drives(world, other));
                    Assert.Null(DailyCar.GoMs(world, other, 2 * Hour, 100, 30, now)); // nem o motor o oferece
                    if (CareerWork.IsAway(world, other)) walked++;
                }

                if (!DailyCar.OnRoad(world, driver)) continue;
                street++;
                var at = DailyCar.BodySpot(trip, now)!.Value;
                Assert.Equal(at, driver.CurrentLocation);
                Assert.Contains(at, DailyCar.InPark(trip, now) ? trip.Foot! : trip.Route); // a pé até o carro (o chamado) ou ao volante
            }
        });
        Assert.True(couple >= 3, $"o casal saiu de carro {couple} vezes");
        Assert.True(trips.Count >= 15 && street >= trips.Count, $"{trips.Count} idas, {street} amostras na rua");
        Assert.Superset(new HashSet<string> { "store", "trip", "call" }, kinds); // a compra grande, o passeio, o chamado longe
        Assert.True(walked > 0, "ninguém saiu a pé com o carro fora: o aceite não foi exercitado");
        Assert.All(trips.Values, t => Assert.True(t.HomeMs > t.OutMs));
        Until(run, () => run.World.Buildings.All(b => b.Edit?.Trip is null)); // e nenhum ficou perdido
    }

    /// <summary>Quem sai de casa de carro anda da porta até ele, e dele até a porta na volta, à vista; os segundos cabem na hora marcada de chegada e de volta.</summary>
    [Fact]
    public void Who_leaves_home_by_car_walks_from_the_door_to_it_and_back_and_the_walk_is_inside_the_time_of_the_trip()
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        var door = PlayerGround.DoorOf(home)!.Value;
        long walk = trip.Foot!.Count * trip.FootCellMs, back = world.Careers!.Outings!.Single(o => o.Npc == marina.Id.Value).BackMs;
        Assert.Equal(back, trip.HomeMs + walk);
        Assert.Equal((door.Door, door.Doorstep), (trip.Foot[0], trip.Foot[1]));
        Assert.Equal(1, Math.Max(Math.Abs(trip.Foot[^1].X - trip.Route[0].X), Math.Abs(trip.Foot[^1].Y - trip.Route[0].Y))); // acaba ao lado do carro
        Assert.InRange(trip.FootCellMs, (long)(world.Players.CellM / world.Players.WalkMps * 1000) - 1, (long)(world.Players.CellM / world.Players.WalkMps * 1000) + 1); // no passo de gente

        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        List<CellCoord> going = [], coming = [];
        while (Now(world) < back - 1)
        {
            bool parked = Now(world) < trip.OutMs || Now(world) >= trip.HomeMs;
            if (parked)
            {
                var state = CityOf(world);
                var at = state.Npcs.Single(n => n.Id == marina.Id).Location;
                var list = Now(world) < trip.OutMs ? going : coming;
                if (list.Count == 0 || list[^1] != at) list.Add(at);
                Assert.Equal(trip.Route[0], DailyCar.Spot(trip, Now(world))); // o carro espera na vaga
            }
            else run.Host.SetManualDelta(Now(world) < trip.HomeMs - 6 * Minute ? 5 * (int)Minute : 250);
            run.Host.Cycle(run.Service);
        }

        Assert.Equal(trip.Foot, going);
        Assert.Equal(trip.Foot.Reverse(), coming);
        run.Host.SetManualDelta(null);
        Until(run, () => home.Edit?.Trip is null, 1);
        Assert.Equal(home.Id.Value, PlayerGround.InsideBuilding(world, marina));
    }

    /// <summary>Sem o bloco, a busca do móvel é a de antes: os dois já saem no carro, da vaga, e chegam nele, sem andar até a porta.</summary>
    [Fact]
    public void Without_the_block_who_fetches_the_sofa_is_already_in_the_car_as_before()
    {
        var run = Couple(body: false, startHour: 16, seed: 4226, root => SandboxFixtures.WithoutDailyCar(root));
        NpcFetchesFurniture422Tests.BuyAsPlan(run.World, run.Marina, "sofa");
        Until(run, () => HomeHaulTrip.IsAway(run.Marina) && HomeHaulTrip.IsAway(run.Rafael), 48);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        while (HomeHaulTrip.IsAway(run.Marina))
        {
            foreach (var who in new[] { run.Marina, run.Rafael }) Assert.True(who.BodyTask is not { } task || HomeHaulTrip.InCar(task), $"{who.Name}: {who.BodyTask}");
            run.Host.Cycle(run.Service);
        }
    }

    /// <summary>Quem busca o móvel de carro e quem vai junto também andam até ele e dele até a porta.</summary>
    [Fact]
    public void Who_fetches_the_sofa_and_who_goes_along_walk_to_the_car_and_from_it_to_the_door()
    {
        var run = Couple(body: false, startHour: 16, seed: 4226);
        var world = run.World;
        var home = HomeOf(world, run.Marina);
        NpcFetchesFurniture422Tests.BuyAsPlan(world, run.Marina, "sofa");
        var (door, park) = (PlayerGround.DoorOf(home)!.Value, HomeFreight.FrontOf(world, home)!.Value.Park);
        Until(run, () => HomeHaulTrip.IsAway(run.Marina) && HomeHaulTrip.IsAway(run.Rafael), 48);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        Dictionary<long, List<CellCoord>> afoot = new() { [run.Marina.Id.Value] = [], [run.Rafael.Id.Value] = [] };
        bool drove = false;
        while (HomeHaulTrip.IsAway(run.Marina))
        {
            drove |= HomeFreight.DriverOf(world, home) is not null;
            foreach (var who in new[] { run.Marina, run.Rafael })
                if (who.BodyTask is { } task && !HomeHaulTrip.InCar(task) && (afoot[who.Id.Value] is not { Count: > 0 } seen || seen[^1] != who.CurrentLocation)) afoot[who.Id.Value].Add(who.CurrentLocation);
            if (HomeFreight.DriverOf(world, home) is null) Assert.Equal(park, HomeFreight.CarCell(world, home)); // o carro espera na vaga
            Assert.Null(DailyCar.GoMs(world, run.Marina, 2 * Hour, 100, 30, Now(world))); // ninguém mais o pega
            run.Host.Cycle(run.Service);
        }

        Assert.True(drove);
        foreach (var cells in afoot.Values)
        {
            Assert.Equal((door.Door, door.Doorstep), (cells[0], cells[1]));
            Assert.Contains(park, cells); // desceu do carro
            Assert.Equal(door.Doorstep, cells[^1] == door.Door ? cells[^2] : cells[^1]);
        }
    }

    [Fact]
    public void Who_leaves_by_car_is_seen_driving_the_whole_route_out_and_back_and_the_car_with_them()
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250); // o passo de quem olha de perto
        var cells = new HashSet<CellCoord>();
        LivingScopeState? before = null;
        int gone = 0;
        while (Now(world) < trip.HomeMs - 1)
        {
            var state = CityOf(world);
            if (before is not null) Assert.Equal(state, LivingDeltaReducer.Apply(before, ScopeDeltaBuilder.Diff(state.Tick, before, state)));
            before = state;
            var car = state.Cars.Single(c => c.Id == home.Id.Value);
            Assert.Equal((trip.Driver, trip.OutMs, trip.HomeMs, trip.CellMs, trip.Off), (car.Trip!.Driver, car.Trip.OutMs, car.Trip.HomeMs, car.Trip.CellMs, car.Trip.Off));
            Assert.Equal(trip.Route, car.Trip.Route);
            var drawn = state.Npcs.SingleOrDefault(n => n.Id == marina.Id);
            var resident = CityProjector.Build(world, marina.City).Value!.Residents.SingleOrDefault(r => r.Id == marina.Id);
            var spot = DailyCar.BodySpot(trip, Now(world));
            Assert.Equal(spot, drawn?.Location);
            Assert.Equal(spot, resident?.Location);
            if (spot is { } at) cells.Add(at);
            else
            {
                gone++;
                run.Host.SetManualDelta(null); // fora do mapa: pula até perto da volta
                run.Host.SetAccelerated(true);
                Until(run, () => Now(world) >= trip.HomeMs - (trip.Route.Count + 2) * trip.CellMs - 10 * Minute);
                run.Host.SetAccelerated(false);
                run.Host.SetManualDelta(250);
                while (DailyCar.Spot(trip, Now(world)) is null) run.Host.Cycle(run.Service);
                before = null;
                continue;
            }

            run.Host.Cycle(run.Service);
        }

        Assert.True(gone > 0);
        Assert.True(cells.Count >= trip.Route.Distinct().Count() - 1, $"{cells.Count} de {trip.Route.Distinct().Count()} células à vista");
        Until(run, () => home.Edit?.Trip is null, 1);
        Assert.False(CareerWork.IsAway(world, marina));
        var back = CityOf(world).Cars.Single(c => c.Id == home.Id.Value);
        Assert.Equal((trip.Route[0], (CarTripVisual?)null), (back.Location, back.Trip)); // na vaga de casa
    }

    /// <summary>Nenhuma ida atravessa o carro parado de outra casa: do meio de um ao meio do outro sobra a pegada dos dois, em qualquer rumo (o carro tem 4,2 × 1,8 m e a célula 1,5 m). E toda ida anda.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void No_car_drives_through_the_parked_car_of_another_house(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var parked = DailyCar.InCity(run.World, run.World.Cities.First().Id);
        Assert.True(parked.Count >= 4);
        var routes = new HashSet<string>();
        Live(run, 14, w =>
        {
            foreach (var b in w.Buildings)
            {
                if (b.Edit?.Trip is not { } trip || !routes.Add($"{b.Id.Value}:{string.Join(" ", trip.Route)}")) continue;
                Assert.True(trip.Route.Count > 3, $"a casa {b.Id.Value} não saiu da vaga");
                var line = CarBays1418Tests.LineOf(trip);
                foreach (var other in parked.Where(p => p.Home != b.Id.Value))
                    for (double at = 0; at <= line.Count - 1; at += 0.2) // #1432: a lataria dos dois, também na curva
                    {
                        var car = CarBays1418Tests.CarOn(line, at);
                        Assert.False(CarBays1418Tests.Cross(car, CarBays1418Tests.CarAt(other.Cell, other.HeadX)), $"o carro da casa {b.Id.Value} passa em {car}, em cima do da casa {other.Home}, parado em {other.Cell}");
                    }
            }
        });
        Assert.True(routes.Count >= 4);
    }

    /// <summary>Quem sai para passear está de volta antes da refeição da casa: o casal segue comendo junto (em 48 sementes, 29,9 refeições a dois por quinzena com o carro e 29,7 sem ele).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_ride_ends_before_the_meal_of_the_house()
    {
        int rides = 0;
        foreach (ulong seed in new ulong[] { 275, 11, 280, 1 })
        {
            var run = Couple(body: false, 7, seed, root => SandboxFixtures.WithoutNewShops(root)); // sem a loja de roupa e o bar (#1534, #1281): com eles, na semente 275, o Marcos acorda no instante em que a Helena sai, e a refeição dele passa a cair na volta
            var seen = new HashSet<(long, long)>();
            Live(run, 14, w =>
            {
                foreach (var b in w.Buildings)
                {
                    if (b.Edit?.Trip is not { } trip || seen.Contains((b.Id.Value, trip.OutMs)) || w.Careers?.Outings?.Any(o => o.Npc == trip.Driver && o.Item == "day-trip") != true) continue;
                    seen.Add((b.Id.Value, trip.OutMs));
                    var driver = w.FindNpc(new NpcId(trip.Driver))!;
                    Assert.False(HomePlan.MealAtHand(w, driver, trip.HomeMs), $"semente {seed}: {driver.Name} volta do passeio na hora da refeição");
                }
            });
            rides += seen.Count;
        }

        Assert.True(rides >= 8, $"só {rides} passeios em quatro quinzenas");
    }

    [Fact]
    public void The_drawn_point_is_the_engines_clock_over_the_route_both_ways()
    {
        var trip = new CarTrip(1, 1000, 100_000, 400, 0, 0, [new(5, 5), new(6, 5), new(7, 5), new(7, 6)], true);
        Assert.Equal((5.5, 5.5, 1, 0), DailyCar.PointOf(trip, 1000));
        Assert.Equal((6.0, 5.5, 1, 0), DailyCar.PointOf(trip, 1200));
        Assert.Equal((7.5, 6.0, 0, 1), DailyCar.PointOf(trip, 2000));
        Assert.Null(DailyCar.PointOf(trip, 2200)); // saiu do mapa
        Assert.Equal((7.5, 6.0, 0, -1), DailyCar.PointOf(trip, 99_000));
        Assert.Equal((5.5, 5.5, -1, 0), DailyCar.PointOf(trip, 100_000));
    }

    // ------------------------------------------------------------------------------------------------ a escolha

    [Fact]
    public void Far_or_loaded_or_in_the_rain_goes_by_car_and_near_goes_on_foot()
    {
        var run = Couple(body: false, 18, 275);
        run.Host.Cycle(run.Service);
        var (world, who) = (run.World, run.Marina);
        void Rain(bool on) { foreach (var row in world.Weather!.Regions) (row.Kind, row.Wet, row.PrecipTenths) = on ? (Precipitation.Rain, true, 120) : (Precipitation.None, false, 0); }
        Rain(false);
        long? Go(double walkMin, long units) => DailyCar.GoMs(world, who, (long)(walkMin * Minute), units, 20, Now(world));
        Assert.InRange(Go(40, 0)!.Value, 2 * Minute, 20 * Minute); // longe, e mais depressa
        Assert.NotNull(Go(13, 0));
        Assert.Null(Go(11, 0)); // dá para ir a pé
        Assert.NotNull(Go(11, 10)); // com compra grande, não
        Assert.Null(Go(11, 9));
        Assert.Null(Go(5, 100)); // ao lado, nem com ela
        Rain(true);
        Assert.NotNull(Go(11, 0)); // na chuva também
        Assert.Null(Go(5, 0));
    }

    /// <summary>O carro e o veículo que a casa inventou (#304) não saem na mesma ida: vai-se no que chega antes, e quem vai de carro não leva o outro nem conta como quem andou.</summary>
    [Theory]
    [InlineData(2.8, true)]
    [InlineData(14.0, false)]
    public void The_car_and_the_ride_the_house_made_never_leave_on_the_same_trip(double mps, bool byCar)
    {
        var run = Couple(body: false, 18, 275);
        run.Host.Cycle(run.Service);
        var (world, who) = (run.World, run.Marina);
        world.AddKind(new ObjectDescriptor("made-1", "vehicle", [], 0, []), new HomeItem("made-1", "seat", 60, 0, 1000, Ride: new HomeRide(mps, 2)), new HomeHeft(20, 300),
            new PlanGoal("made-1", "made-1", "x", 0, []));
        world.MakingsLedger().Kinds.Add(new MadeKind { Id = "made-1", Inventor = -1, Ride = new RideShape(2, 0.6, 0.04, 1.1, 0.06) });
        var edit = HomeCommands.Editable(world, HomeOf(world, who));
        edit.Added.Add(new EditedPiece("made-1", 0, 0, 2, 2, 0));
        edit.Touch();
        long now = Now(world), walk = 40 * Minute, go = ShopTrip.GoMs(world, who, walk, 0, 20, now, onFoot: false);
        Assert.Equal(byCar, DailyCar.GoMs(world, who, walk, 0, 20, now) == go);
        Assert.Equal(byCar, go < Making.TripMs(world, who, walk, now));
        double walked = Making.WalkedHours(world, who, now);
        ShopTrip.Leave(world, Ctx(world), who, (now + go, now + 2 * go + 20 * Minute), "ga", "gb", now, who.CurrentLocation, null, walk);
        Assert.Equal(byCar, HomeOf(world, who).Edit!.Trip is not null);
        Assert.Equal(byCar ? 0 : 1, world.Makings!.Out.Count);
        Assert.Equal(walked, Making.WalkedHours(world, who, now), 6);
    }

    /// <summary>Um carro, um motorista: com alguém da casa ao volante, mesmo sem encomenda nenhuma no livro dela, os outros vão a pé; quem dirige o carro de outra casa não conta.</summary>
    [Theory]
    [InlineData(HomeFreight.DriveAction)]
    [InlineData(HomeHaulTrip.RideAction)]
    public void Nobody_takes_the_car_someone_of_the_house_is_already_in(string action)
    {
        var run = Couple(body: false, 18, 275);
        run.Host.Cycle(run.Service);
        var (world, home) = (run.World, HomeOf(run.World, run.Marina));
        long now = Now(world);
        Assert.True(home.Edit is null or { Parcels.Count: 0 });
        var stranger = world.Npcs.First(n => n.IsAlive && n.Household != run.Marina.Household && HomeLife.HomeOf(world, n) is not null);
        void In(Npc npc, Building car) => npc.SetBodyTask(new BodyTask(action, now, now + Hour) { Building = car.Id.Value });

        In(stranger, HomeOf(world, stranger));
        Assert.NotNull(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, 20, now));
        In(run.Rafael, home);
        Assert.Null(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, 20, now));
    }

    /// <summary>Quem vai olhar a loja longe vai de carro, e o carro vai junto: a conta do tempo e o carro são a mesma decisão.</summary>
    [Fact]
    public void Whoever_goes_window_shopping_in_driving_time_has_the_car()
    {
        var run = Couple(body: false, 14, 275, root =>
        {
            var daily = SandboxFixtures.Daily296(root); // a loja de móveis fica a poucos minutos: nesta casa até isso pede carro
            (daily["shortWalkMin"], daily["minWalkMin"], daily["parkMin"]) = (0, 0, 0);
        });
        var world = run.World;
        var item = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "window-shop");
        var store = world.Workplaces.Single(w => w.LocationType.Id == item.Outing!.Store);
        Until(run, () => PastimeOuting.Start(world, Ctx(world), run.Marina, item, 0, world.Rng.OneShot("t"), Now(world)));
        long walk = ShopTrip.WalkMs(world, run.Marina, store, item.Outing!.WalkMin);
        long went = world.Scheduler.Snapshot().Where(e => e.Payload?.StartsWith($"{run.Marina.Id.Value}|") == true && e.Payload.EndsWith("|oa")).Max(e => e.TargetMs) - Now(world);
        Assert.Equal(went < walk, HomeOf(world, run.Marina).Edit?.Trip is not null);
        Assert.True(went < walk, $"{went} de {walk}");
    }

    /// <summary>O chamado de fora: do posto o oficial anda até o carro em casa, sai com ele, volta com ele à vaga e anda até o posto. Nunca salta: de um passo ao outro o corpo à vista anda uma célula.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_tradesman_walks_to_the_car_for_the_call_and_back_to_the_post()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var home = HomeOf(world, paulo);
        Until(run, () => home.Edit?.Trip is { Foot: not null }, 14 * 24);
        var trip = home.Edit!.Trip!;
        long walk = trip.Foot!.Count * trip.FootCellMs, back = world.Careers!.JobOf(paulo.Id.Value)!.CallBackMs;
        Assert.Equal((trip.HomeMs + walk, trip.Route[0]), (back, DailyCar.Spot(trip, trip.OutMs)!.Value));
        Assert.Contains("vem buscar o carro", DailyCar.Out(world, home));
        Assert.True(Near(trip.Foot[^1], trip.Route[0]) <= 4, "a caminhada acaba ao lado do carro");
        var copy = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy)); // gravado no meio da caminhada
        Assert.Equal(trip.Foot, copy.FindBuilding(home.Id)!.Edit!.Trip!.Foot);

        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        var (walked, returned) = (new HashSet<CellCoord>(), new HashSet<CellCoord>());
        CellCoord? last = null;
        while (Now(world) < back - 1)
        {
            var drawn = CityOf(world).Npcs.SingleOrDefault(n => n.Id == paulo.Id);
            if (Now(world) < trip.OutMs) walked.Add(drawn!.Location);
            if (Now(world) >= trip.HomeMs) returned.Add(drawn!.Location);
            if (drawn is null)
            {
                Assert.True(Now(world) > trip.OutMs && Now(world) < trip.HomeMs);
                run.Host.SetManualDelta(trip.HomeMs - (trip.Route.Count + 4) * trip.CellMs - Now(world) > 6 * Minute ? 5 * (int)Minute : 500);
            }
            else
            {
                if (last is { } was) Assert.True(Near(was, drawn.Location) <= (Now(world) == trip.OutMs || Math.Abs(Now(world) - trip.OutMs) < 1000 || Math.Abs(Now(world) - trip.HomeMs) < 1000 ? 5 : 2), $"de {was} para {drawn.Location}");
                run.Host.SetManualDelta(500);
            }

            last = drawn?.Location;
            run.Host.Cycle(run.Service);
        }

        Assert.True(walked.Count >= trip.Foot.Count - 1 && returned.Count >= trip.Foot.Count - 1, $"{walked.Count} e {returned.Count} de {trip.Foot.Count}");
        run.Host.SetManualDelta(null);
        Until(run, () => home.Edit?.Trip is null, 1);
        Assert.Equal(world.Workplaces.Single(w => w.Id.Value == world.Careers.JobOf(paulo.Id.Value)!.Employer).Location, paulo.CurrentLocation);

        static int Near(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    [Fact]
    public void The_worker_with_a_far_job_drives_and_leaves_home_later_and_the_other_keeps_the_car_free_for_them()
    {
        long Leaves(bool car)
        {
            var run = Couple(body: false, 3, 275, car ? null : root => SandboxFixtures.WithoutDailyCar(SandboxFixtures.WithoutBus(root))); // #1367: a pé, sem a garagem de ônibus
            var (world, rafael) = (run.World, run.Rafael);
            var job = world.Careers!.JobOf(rafael.Id.Value)!;
            job.Employer = world.Workplaces.Single(w => w.LocationType.Id == 6).Id.Value; // um empregador fora do bairro: vale a distância do dado (40 min a pé)
            CareerWork.RefreshCommute(world, rafael, job, CareerWork.CatalogOf(world)!.Find(job.Career)!);
            if (car) // a Marina não leva o carro numa ida que não volta antes de ele sair para o turno
            {
                var next = CareerWork.NextShift(world, CareerWork.CatalogOf(world)!, job, Now(world))!.Value;
                Assert.Null(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, (int)((next.Leave - Now(world)) / Minute), Now(world)));
                Assert.NotNull(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, 20, Now(world)));
            }

            Until(run, () => job.DepartMs > 0);
            var trip = HomeOf(world, rafael).Edit?.Trip;
            Assert.Equal(car, trip?.Driver == rafael.Id.Value);
            if (car)
            {
                long walk = trip!.Foot!.Count * trip.FootCellMs;
                Assert.Equal((job.DepartMs, job.ReturnMs), (trip.OutMs - walk, trip.HomeMs + walk)); // a pé até o carro, dentro da hora
                Assert.Null(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, 20, Now(world))); // o outro fica a pé
                Until(run, () => HomeOf(world, rafael).Edit?.Trip is null);
                Assert.InRange(Now(world), trip.HomeMs, trip.HomeMs + 6 * Minute);
            }

            return job.DepartMs == 0 ? trip!.OutMs : job.DepartMs;
        }

        Assert.InRange(Leaves(car: true) - Leaves(car: false), 20 * Minute, 40 * Minute); // a ida encurta: sai mais tarde
    }

    [Fact]
    public void While_one_is_out_with_the_car_the_other_walks_to_the_market_for_the_empty_pantry()
    {
        var (run, home, trip) = Out(); // fora do turno dele
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        var house = world.FindHousehold(marina.Household!.Value)!;
        foreach (var (resource, held) in house.Stock.ToList()) house.Withdraw(resource, held);
        rafael.SetHunger(15, world.CurrentDate.TotalHours);
        Until(run, () => world.Food?.Of(house.Id.Value)?.Trip is not null, 6);
        Assert.Equal(rafael.Id.Value, world.Food!.Of(house.Id.Value)!.Trip!.Npc);
        Assert.True(Now(world) < trip.HomeMs, "só foi depois que o carro voltou");
        Assert.Equal(marina.Id.Value, home.Edit!.Trip!.Driver); // o carro segue com ela: ele foi a pé
    }

    [Fact]
    public void The_player_of_the_house_is_told_who_took_the_car_and_reads_when_a_trip_is_by_car()
    {
        var run = Couple(body: true, 18, 275);
        run.Host.Cycle(run.Service);
        var world = run.World;
        string offers = string.Join('\n', PlayerInteractions.Offers(world, run.Marina).SelectMany(o => o.Uses ?? []).Select(u => u.Name));
        Assert.Contains("min de carro", offers);
        var home = HomeOf(world, run.Rafael);
        Drive(run, run.Rafael);
        string after = string.Join('\n', PlayerInteractions.Offers(world, run.Marina).SelectMany(o => o.Uses ?? []).Select(u => u.Name));
        Assert.DoesNotContain("min de carro", after);
        Assert.Contains("Rafael já vem buscar o carro", HomeCommands.Check(world, run.Marina, home.Id.Value, "drive:shop").Error); // ainda anda da porta até ele
        Until(run, () => Now(world) >= home.Edit!.Trip!.OutMs);
        Assert.Contains("o carro saiu com Rafael", HomeCommands.Check(world, run.Marina, home.Id.Value, "drive:shop").Error);
        var view = HomeView.Of(world, run.Marina)!.Haul!.Car!;
        Assert.Equal(("Rafael", true), (view.With, view.BackText is { Length: > 0 }));
    }

    // ------------------------------------------------------------------------------------------------ o que pode dar errado

    /// <summary>#835: a cabine abriga do frio como um prédio (quem busca o móvel ao volante ou de carona anda na rua do mapa); a pé, sente o tempo da rua.</summary>
    [Theory]
    [InlineData(HomeFreight.DriveAction, true)]
    [InlineData(HomeHaulTrip.RideAction, true)]
    [InlineData(HomeHaulTrip.WalkAction, false)]
    public void The_cabin_shelters_from_the_cold(string action, bool sheltered)
    {
        var run = Couple(body: false, 7, 275);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        marina.MoveTo(HomeFreight.FrontOf(world, home)!.Value.Park, Ctx(world).CurrentTick);
        marina.ExitBuilding();
        double street = Wardrobe.FeltC(world, marina)!.Value;
        marina.SetBodyTask(new BodyTask(action, Now(world), Now(world) + 10 * Minute) { Building = home.Id.Value });
        Assert.Equal(sheltered ? Wardrobe.Rules(world)!.Moments.IndoorC : 0, Wardrobe.FeltC(world, marina)!.Value - street, 6);
    }

    /// <summary>O carro que ficou sem ninguém: parado em <paramref name="at"/>, sem motorista no retrato, até alguém da casa andar até ele e trazê-lo; só anda com quem o buscou nele.</summary>
    private static void BroughtBack(Run run, Building home, long seconds = 48 * 3600)
    {
        var world = run.World;
        var at = HomeFreight.CarCell(world, home);
        run.Host.SetAccelerated(false);
        long stop = Now(world) + seconds * 1000;
        bool walked = false, drove = false;
        while (home.Edit?.Trip is { } trip)
        {
            Assert.True(Now(world) < stop, "ninguém o buscou");
            if (trip.Fetch)
            {
                run.Host.SetManualDelta(500);
                var who = world.FindNpc(new NpcId(trip.Driver))!;
                bool moving = DailyCar.PointOf(trip, Now(world)) is not null;
                Assert.Equal(DailyCar.BodySpot(trip, Now(world)), who.CurrentLocation);
                Assert.True(DailyCar.OnRoad(world, who) && who.Interior is null);
                walked |= !moving && who.CurrentLocation == at;
                drove |= moving;
                if (!moving) Assert.Equal(at, HomeFreight.CarCell(world, home));
            }
            else
            {
                run.Host.SetManualDelta((int)Minute);
                Assert.True(trip.Lost && DailyCar.PointOf(trip, Now(world)) is null);
                Assert.Equal(at, HomeFreight.CarCell(world, home));
            }

            run.Host.Cycle(run.Service);
        }

        Assert.True(walked && drove, "o carro voltou sem quem o trouxesse");
        Assert.Equal(HomeFreight.FrontOf(world, home)!.Value.Park, HomeFreight.CarCell(world, home));
        Assert.Null(DailyCar.Out(world, home));
    }

    [Fact]
    public void Who_dies_at_the_wheel_leaves_the_car_there_and_someone_of_the_house_brings_it_home()
    {
        var (run, home, trip) = Out();
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        Until(run, () => Now(run.World) >= trip.OutMs + (trip.Route.Count - 1) * trip.CellMs / 2);
        run.Marina.Die(run.World.CurrentDate);
        run.Host.Cycle(run.Service);
        run.Host.Cycle(run.Service);
        Assert.Contains(HomeFreight.CarCell(run.World, home), trip.Route.Skip(1).SkipLast(1));
        BroughtBack(run, home);
        Assert.True(Now(run.World) >= trip.HomeMs); // a casa só dá pela falta dele na hora da volta
    }

    /// <summary>Numa casa em que só há o corpo do jogador, o motor não o manda buscar o carro: o que ficou fora do mapa aparece na entrada do bairro, e o jogador o dirige para casa.</summary>
    [Fact]
    public void Nobody_moves_the_players_body_to_the_car_and_the_player_can_drive_it_home()
    {
        var (run, home, trip) = Out();
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        Until(run, () => Now(world) > trip.OutMs + trip.Route.Count * trip.CellMs);
        marina.Die(world.CurrentDate);
        Assert.True(PlayerCommands.Incarnate(world, Ctx(world), rafael.Id, "p1").IsSuccess);
        Until(run, () => home.Edit?.Trip is { Lost: true, Off: false }, 48);
        Assert.False(HomeHaulTrip.IsAway(rafael) || DailyCar.Drives(world, rafael));
        rafael.SetBodyTask(null);
        Assert.Contains("longe", HomeCommands.Check(world, rafael, home.Id.Value, "drive:home").Error);
        rafael.ExitBuilding();
        rafael.SetFine(null);
        rafael.MoveTo(home.Edit!.Trip!.Route[^1], world.CurrentDate.TotalHours);
        var drive = HomeCommands.Apply(world, Ctx(world), rafael, home.Id.Value, "drive:home");
        Assert.True(drive.IsSuccess, drive.Error);
        Assert.Null(home.Edit.Trip);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        Until(run, () => home.Edit.Car is null, 1);
        Assert.Equal(HomeFreight.FrontOf(world, home)!.Value.Park, HomeFreight.CarCell(world, home));
    }

    // ------------------------------------------------------------------------------------------------ quem muda de casa com o carro na rua

    /// <summary>Quem dirige deixa a casa no meio da ida: separa-se (só ela muda) ou a família toda se muda.</summary>
    private static Building Moved(Run run, bool alone)
    {
        var world = run.World;
        var lucia = HomeOf(world, world.Npcs.Single(n => n.Name == "Dona Lúcia"));
        var house = world.FindHousehold(run.Marina.Household!.Value)!;
        if (alone)
        {
            LivingWorld.Simulation.Population.Family.UnionDissolution.Separate(world, Ctx(world), run.Marina, run.Rafael, LivingWorld.Domain.Population.Family.UnionEndMode.Separation);
            house = world.FindHousehold(run.Marina.Household!.Value)!;
        }

        world.MoveHousehold(house, lucia.Id, new CellCoord(0, 0));
        Assert.Equal(lucia.Id, HomeOf(world, run.Marina).Id);
        return lucia;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_leaves_the_house_during_the_trip_brings_its_car_back_to_it_and_walks_to_the_new_one(bool alone)
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        Until(run, () => Now(world) > trip.OutMs + trip.Route.Count * trip.CellMs);
        var fresh = Moved(run, alone);
        Assert.True(DailyCar.Drives(world, marina));
        run.Host.SetAccelerated(false);
        bool seen = false;
        while (home.Edit?.Trip is { } now)
        {
            Assert.True(Now(world) < trip.HomeMs + 10 * Minute, "o carro não voltou");
            run.Host.SetManualDelta(Now(world) + Minute < trip.HomeMs - trip.Route.Count * trip.CellMs ? (int)Minute : 500);
            if (DailyCar.BodySpot(now, Now(world)) is { } spot)
            {
                seen = true;
                Assert.Equal(spot, marina.CurrentLocation);
                Assert.Null(marina.Interior);
            }

            run.Host.Cycle(run.Service);
        }

        Assert.True(seen && !DailyCar.Drives(world, marina));
        Assert.Equal(HomeFreight.FrontOf(world, home)!.Value.Park, HomeFreight.CarCell(world, home)); // o carro é da casa que ela deixou
        Assert.True(fresh.Edit is null or { Trip: null, Car: null });
        Assert.True(marina.Interior is null && marina.CurrentLocation == new CellCoord(trip.RestX, trip.RestY), $"{marina.CurrentLocation}");
        Until(run, () => marina.Interior?.Building == fresh.Id, 24);
    }

    [Theory]
    [InlineData(Jail)]
    [InlineData(Kidnap)]
    public void Who_moved_out_during_the_trip_and_was_then_taken_is_not_pulled_from_there_by_the_car(string how)
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        Until(run, () => Now(world) > trip.OutMs + trip.Route.Count * trip.CellMs);
        Moved(run, alone: true);
        var cell = Taken(run, marina, how);
        Assert.False(DailyCar.Drives(world, marina));
        run.Host.SetAccelerated(false);
        while (Now(world) < trip.HomeMs + 2 * Minute)
        {
            run.Host.SetManualDelta(Now(world) + Minute < trip.HomeMs - trip.Route.Count * trip.CellMs ? (int)Minute : 500);
            run.Host.Cycle(run.Service);
            Assert.Equal(cell, marina.CurrentLocation);
        }

        if (home.Edit?.Trip is not null) BroughtBack(run, home); // o Rafael, que ficou
    }

    /// <summary>O passo do carro nunca mexe em quem não pode dirigir, mesmo que ninguém tenha encerrado a ida: o carro para onde está.</summary>
    [Theory]
    [InlineData("caída")]
    [InlineData("arremessada")]
    [InlineData("num prédio")]
    public void The_car_never_moves_a_body_that_cannot_drive_and_stops_without_it(string how)
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        Until(run, () => Now(world) >= trip.OutMs + (trip.Route.Count - 1) * trip.CellMs / 2);
        if (how == "caída") marina.SetBodyTask(new BodyTask(Fainting.FaintAction, Now(world), Now(world) + 30 * Minute));
        else if (how == "arremessada") marina.SetCombat((marina.Combat ?? new CombatState()) with { Thrown = new ThrownBody(ThrownHow.Fall, Impacts.Body, Now(world), Now(world) + 1000, Now(world) + 30 * Minute, 0, 0, []) });
        else Assert.True(LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, marina, home.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(1, 1)).IsSuccess);
        var cell = marina.CurrentLocation;
        DailyCar.Step(world, Ctx(world), home, trip.OutMs);
        Assert.Equal(cell, marina.CurrentLocation);
        Assert.True(home.Edit!.Trip is { Lost: true });
        Assert.False(DailyCar.Drives(world, marina));
    }

    /// <summary>Acelerado, a hora do carro na vaga e a da volta do chamado caem no mesmo passo de 5 min: o marceneiro está no posto dele, e não parado na rua ao lado do carro.</summary>
    [Theory]
    [InlineData(275UL)]
    [InlineData(280UL)]
    [Trait("Speed", "Slow")]
    public void Sped_up_the_tradesman_is_back_at_the_post_when_the_call_ends(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var world = run.World;
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var home = HomeOf(world, paulo);
        int calls = 0;
        for (long stop = Now(world) + 14 * Day; Now(world) < stop;)
        {
            var trip = home.Edit?.Trip;
            run.Host.Cycle(run.Service);
            if (trip?.Foot is null || trip.Driver != paulo.Id.Value || (trip.RestX, trip.RestY) == (HomeFreight.FrontOf(world, home)!.Value.Front.X, HomeFreight.FrontOf(world, home)!.Value.Front.Y) || home.Edit?.Trip is not null) continue;
            calls++;
            Assert.Equal(new CellCoord(trip.RestX, trip.RestY), paulo.CurrentLocation);
        }

        Assert.True(calls >= 2, $"{calls} chamados de carro em 14 dias");
    }

    /// <summary>Custo no bairro em metros reais (#468): a busca com teto de passos acha a mesma rota da busca inteira, recusa a que passa do teto e olha bem menos chão.</summary>
    [Fact]
    public void The_search_with_a_step_limit_finds_the_very_same_route_and_looks_at_far_less_ground()
    {
        var world = Couple(body: false, 7).World;
        var walker = world.Npcs.First(n => n.Interior is null || n.IsAlive);
        var fronts = world.Households.Select(h => world.FindBuilding(h.Dwelling!.Value)!).Select(b => HomeFreight.FrontOf(world, b)!.Value.Front).Distinct().ToList();
        long whole = 0, limited = 0;
        int compared = 0;
        foreach (var from in fronts)
            foreach (var to in fronts.Where(c => c != from))
            {
                if (Search(from, to, int.MaxValue, ref whole) is not { } path) continue;
                Assert.Equal(path, Search(from, to, path.Count, ref limited));
                Assert.Equal(path, Search(from, to, path.Count + 4, ref limited));
                Assert.Null(Search(from, to, path.Count - 1, ref limited));
                compared++;
            }

        Assert.True(compared >= 12, $"{compared} rotas entre casas");
        Assert.True(limited / 3 < whole / 2, $"com teto {limited / 3} células, sem teto {whole}");

        List<CellCoord>? Search(CellCoord from, CellCoord to, int max, ref long looked)
        {
            long seen = 0;
            var route = PlayerWalk.Route(world, walker, 0, from, to, c => { seen++; return PlayerGround.At(world, c, 0); }, null, max);
            looked += seen;
            return route;
        }
    }

    private const string Jail = "preso", Kidnap = "sequestrado", Gone = "fora do mundo";
    private const string Walking = "a pé até o carro", Road = "na rua", OffMap = "fora do mapa";

    /// <summary>A pessoa some do meio da ida: presa, sequestrada pelo vizinho, ou fora do mundo com o jogador dela.</summary>
    private static CellCoord Taken(Run run, Npc npc, string how)
    {
        var world = run.World;
        if (how != Gone) world.UseCrime(CrimeRules.Default with { Court = new CourtRules(), Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0 }, Justice = new JusticeRules { WitnessSeeChance = 0, SleepingSeeChance = 0 } });
        if (how == Jail) Assert.True(CourtCustody.Arrest(world, Ctx(world), npc, 0, "furto", "teste"));
        else if (how == Kidnap) Kidnapping.Abduct(world, Ctx(world), world.Npcs.Single(n => n.Name == "Dona Lúcia"), npc, "posse", 0, world.Rng.OneShot("k"));
        else PlayerAway.Leave(world, Ctx(world), npc);
        Assert.Equal(how != Gone, world.IsHeld(npc.Id));
        return npc.CurrentLocation;
    }

    /// <summary>Quem dirige é levado no meio da ida: o carro não mexe mais no corpo, ninguém se senta ao volante (nem a pessoa de id 0), e ele fica parado ali até alguém da casa o buscar. No passo fino e no de hora.</summary>
    [Theory]
    [InlineData(Jail, Walking, false)]
    [InlineData(Jail, Road, false)]
    [InlineData(Jail, Road, true)]
    [InlineData(Jail, OffMap, false)]
    [InlineData(Jail, OffMap, true)]
    [InlineData(Kidnap, Road, false)]
    [InlineData(Kidnap, OffMap, true)]
    [InlineData(Gone, Road, false)]
    [InlineData(Gone, OffMap, true)]
    public void Who_is_taken_in_the_middle_of_the_trip_stays_where_they_were_taken_and_so_does_the_car_until_someone_fetches_it(string how, string when, bool hourly)
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        long leg = (trip.Route.Count - 1) * trip.CellMs, walk = trip.Foot!.Count * trip.FootCellMs;
        Until(run, () => Now(world) >= (when == Walking ? trip.OutMs - walk / 2 : when == Road ? trip.OutMs + leg / 2 : trip.OutMs + leg + Minute));
        Assert.Equal(when != OffMap, DailyCar.OnRoad(world, marina));
        var cell = Taken(run, marina, how);
        if (how != Gone) Assert.DoesNotContain(cell, trip.Route);

        Assert.False(DailyCar.OnRoad(world, marina) || DailyCar.Drives(world, marina));
        if (when == Walking) Assert.True(home.Edit!.Trip is null && DailyCar.Out(world, home) is null); // o carro nem saiu da vaga
        else
        {
            if (when == OffMap) Assert.Contains("o carro saiu com Marina: volta", DailyCar.Out(world, home)); // só o que a casa sabe
            Assert.Equal(0, marina.Id.Value); // os ids começam em 0: ninguém é -1
            Assert.Equal(-1, CarProjector.InCity(world, home.City).Single(c => c.Id == home.Id.Value).Trip!.Driver);
            Assert.True(HomeView.Of(world, run.Rafael)!.Haul!.Car is { Driving: false, Driver: < 0 }, "sem ninguém ao volante");
        }

        var copy = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        while (Now(world) < trip.HomeMs)
        {
            if (hourly) run.Clock.Run(world, 1);
            else
            {
                long left = trip.HomeMs - Now(world);
                run.Host.SetManualDelta(Now(world) > trip.OutMs + leg && left > leg + Minute ? (int)Minute : 500);
                run.Host.Cycle(run.Service);
            }

            Assert.Equal(cell, marina.CurrentLocation); // nem o carro nem a volta do passeio (#1264)
        }

        if (when == Walking) Assert.Null(home.Edit!.Trip);
        else if (home.Edit!.Trip is { Lost: true } or { Fetch: true }) BroughtBack(run, home);
        else Assert.True(hourly && home.Edit.Trip is null); // na hora cheia da volta o Rafael já o trouxe
    }

    /// <summary>#1264: agarrado por um poder com o carro na rua: a ida acaba ali, o corpo não anda mais e o carro fica parado até alguém o buscar.</summary>
    [Fact]
    public void Who_is_grabbed_at_the_wheel_is_not_driven_on_by_the_car()
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        long leg = (trip.Route.Count - 1) * trip.CellMs;
        Until(run, () => Now(world) >= trip.OutMs + leg / 2);
        var cell = marina.CurrentLocation;
        LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.Grab(world, Ctx(world), run.Rafael, marina, new LivingWorld.Simulation.Extraordinary.Mechanics.PowerGrab(100_000, (int)(2 * leg)));
        Assert.True(Seizure.Holds(world, marina));
        Assert.False(DailyCar.OnRoad(world, marina) || CareerWork.IsAway(world, marina));
        while (Seizure.Holds(world, marina))
        {
            Assert.Equal(cell, marina.CurrentLocation);
            run.Host.Cycle(run.Service);
        }

        BroughtBack(run, home);
    }

    /// <summary>Solto antes da hora da volta: está onde foi solto, e o carro, que segue o combinado, não o puxa para a rua.</summary>
    [Fact]
    public void Who_is_released_before_the_car_is_due_is_not_pulled_back_to_the_road()
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        Until(run, () => Now(world) >= trip.OutMs + trip.Route.Count * trip.CellMs + Minute);
        var cell = Taken(run, marina, Jail);
        CourtCustody.Release(world, Ctx(world), world.Crime!.Court!.CustodyOf(marina.Id.Value)!, "teste");
        Assert.False(world.IsHeld(marina.Id));
        DailyCar.Step(world, Ctx(world), home, trip.OutMs);
        DailyCar.End(world, Ctx(world), marina);
        Assert.Equal(cell, marina.CurrentLocation);
        BroughtBack(run, home);
    }

    /// <summary>O marceneiro preso no meio do chamado: nem a hora cheia nem o carro o põem de volta no posto antes da hora da volta.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_tradesman_taken_on_a_call_is_not_put_back_at_the_post_by_the_car()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var home = HomeOf(world, paulo);
        Until(run, () => home.Edit?.Trip is { Foot: not null }, 14 * 24);
        var trip = home.Edit!.Trip!;
        long back = world.Careers!.JobOf(paulo.Id.Value)!.CallBackMs;
        Until(run, () => Now(world) > trip.OutMs + trip.Route.Count * trip.CellMs);
        var cell = Taken(run, paulo, Jail);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        while (Now(world) < trip.HomeMs) // de hora em hora e, na volta do carro pela rua, no passo fino
        {
            if (Now(world) + Hour < back) run.Clock.Run(world, 1);
            else run.Host.Cycle(run.Service);
            Assert.True(paulo.Interior is null && paulo.CurrentLocation == cell, $"{paulo.CurrentLocation} e não {cell}");
        }

        Assert.True(home.Edit!.Trip is null or { Lost: true } or { Fetch: true }); // só o Seu Joaquim o traz
    }

    /// <summary>O carro do turno é de quem pode ir: com o morador do emprego longe preso, o outro usa o carro na hora dele.</summary>
    [Fact]
    public void The_car_of_the_shift_is_free_for_the_other_while_the_worker_is_held()
    {
        var run = Couple(body: false, 3, 275);
        var (world, rafael) = (run.World, run.Rafael);
        var job = world.Careers!.JobOf(rafael.Id.Value)!;
        job.Employer = world.Workplaces.Single(w => w.LocationType.Id == 6).Id.Value;
        CareerWork.RefreshCommute(world, rafael, job, CareerWork.CatalogOf(world)!.Find(job.Career)!);
        int until = (int)((CareerWork.NextShift(world, CareerWork.CatalogOf(world)!, job, Now(world))!.Value.Leave - Now(world)) / Minute);
        Assert.Null(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, until, Now(world)));
        Taken(run, rafael, Jail);
        Assert.NotNull(DailyCar.GoMs(world, run.Marina, 40 * Minute, 0, until, Now(world)));
        Assert.Equal(40 * Minute, DailyCar.CommuteMs(world, rafael, 40 * Minute)); // e o preso não tem carro
        Assert.Null(DailyCar.GoMs(world, rafael, 40 * Minute, 0, 20, Now(world)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void A_world_saved_with_the_car_out_goes_on_exactly_the_same(int minutes)
    {
        var (run, home, _) = Out();
        long at = Now(run.World) + minutes * Minute;
        Until(run, () => Now(run.World) >= at);
        Assert.NotNull(home.Edit!.Trip);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(run.World));
        copy.UsePlayers(null);
        var host = new SimulationHost(new WorldHost(copy, new WorldClock(run.Clock.Systems, run.Clock.MaxIterationsPerTick)));
        host.SetAccelerated(true);
        var service = new PlayerService(new AllEvents());
        for (long stop = Now(copy) + 4 * Hour; Now(copy) < stop;)
        {
            run.Host.Cycle(run.Service);
            host.Cycle(service);
        }

        Assert.Null(copy.FindBuilding(home.Id)!.Edit?.Trip);
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void The_same_seed_gives_the_same_trips_and_looking_never_changes_the_world()
    {
        string Three(bool look)
        {
            var run = Couple(body: false, 7, 11);
            Live(run, 3, world => { if (look) Assert.NotEmpty(CityOf(world).Cars); });
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Three(look: false), Three(look: true));
    }

    // ------------------------------------------------------------------------------------------------ o dado

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_block_the_car_stays_home_and_nothing_is_drawn()
    {
        var run = Couple(body: false, 7, 275, root => SandboxFixtures.WithoutDailyCar(root));
        Live(run, 7, world =>
        {
            Assert.All(world.Buildings, b => Assert.Null(b.Edit?.Trip));
            Assert.Null(DailyCar.GoMs(world, run.Marina, 2 * Hour, 100, 10, Now(world)));
            Assert.All(world.Npcs, n => Assert.NotEqual("trip", CareerWork.ErrandOf(world, n)?.Kind));
        });
        Assert.Empty(CityOf(run.World).Cars);
    }

    /// <summary>O mundo gravado antes da #296 (sem os campos dela no JSON) reabre e se grava igual, byte por byte.</summary>
    [Fact]
    public void A_world_saved_before_the_issue_reopens_to_the_same_canonical_hash()
    {
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(Couple(body: false, 7, 275).World))!;
        Assert.Equal(1, Strip(saved)); // só o bloco do dado: sem carro na rua a ida não se grava
        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(reopened))));
        Assert.Null(DailyCar.RulesOf(reopened));
        string before = WorldSnapshot.CanonicalHash(Couple(body: false, 7, 275, root => SandboxFixtures.WithoutDailyCar(root)).World); // o hash do mundo que nunca teve o bloco
        Assert.Equal(before, WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(reopened, out _)))); // e no formato do banco

        var (run, home, _) = Out(); // o mundo novo com o carro na rua também volta igual do formato do banco
        var copy = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(run.World, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(copy));
        Assert.NotNull(copy.FindBuilding(home.Id)!.Edit!.Trip);

        static int Strip(JsonNode? node) => node switch
        {
            JsonObject o => (o["Daily"] is JsonObject d && d.ContainsKey("MinWalkMin") && o.Remove("Daily") ? 1 : 0) + (o["Trip"] is JsonObject t && t.ContainsKey("Route") && o.Remove("Trip") ? 1 : 0)
                + o.ToList().Sum(p => Strip(p.Value)),
            JsonArray a => a.Sum(Strip),
            _ => 0,
        };
    }

    [Theory]
    [InlineData("minWalkMin", 241)]
    [InlineData("shortWalkMin", 13)] // mais que minWalkMin
    [InlineData("loadUnits", 0)]
    [InlineData("parkMin", -1)]
    [InlineData("streetMps", 0)]
    [InlineData("callWalkMin", 300)]
    [InlineData("slackMin", -1)]
    [InlineData("minAgeYears", 200)]
    public void A_wrong_value_is_refused_with_the_path_of_the_field(string field, int value)
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Daily296(root)[field] = value;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Home.haul.daily." + field, loaded.Error);
    }

    [Fact]
    public void The_kept_street_is_the_one_a_new_search_finds_also_after_a_building_goes_up_on_it()
    {
        var run = Couple(body: false, 7, 275);
        var (world, npc) = (run.World, run.Marina);
        var home = HomeOf(world, npc);
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        CellCoord from = HomeFreight.FrontOf(world, home)!.Value.Park, to = HomeFreight.ShopFront(world, shop).Park;

        var before = DailyCar.Road(world, npc, from, to, [])!;
        Assert.Equal(DailyCar.Search(world, npc, from, to, [])!.Line, before.Line); // #1418: a busca do carro segue a rua
        Assert.Same(before, DailyCar.Road(world, npc, from, to, [])); // a segunda ida não procura de novo
        var middle = before.Cells[before.Cells.Count / 2];
        var car = new HashSet<CellCoord> { middle };
        Assert.Equal(DailyCar.Search(world, npc, from, to, car)!.Line, DailyCar.Road(world, npc, from, to, car)!.Line); // com um carro parado no meio, a rua é outra
        Assert.DoesNotContain(car.Single(), DailyCar.Road(world, npc, from, to, car)!.Cells);

        world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), home.City, home.BuildingTypeId, world.CurrentDate.TotalHours, middle, home.Orientation, shape: home.Shape)); // uma casa nova no meio da rua
        var after = DailyCar.Road(world, npc, from, to, []);
        Assert.NotEqual(before.Line, after?.Line);
        Assert.Equal(DailyCar.Search(world, npc, from, to, [])?.Line, after?.Line);
    }

    [Fact]
    public void The_daily_car_needs_a_car()
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Daily296(root);
        root["Home"]!["haul"]!["fleet"] = new JsonArray();
        Assert.Contains("Home.haul.daily", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>#1460: ao volante, quem leva um golpe não larga o carro: segue, assustada, e o carro chega como chegaria.</summary>
    [Fact]
    public void Who_is_struck_at_the_wheel_drives_on_frightened()
    {
        var (run, home, trip) = Out();
        var (world, marina) = (run.World, run.Marina);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(500);
        Until(run, () => Now(world) >= trip.OutMs + (trip.Route.Count - 1) * trip.CellMs / 2); // no meio da ida
        Assert.True(DailyCar.OnRoad(world, marina));
        Assert.True(world.FineTime);
        var by = world.Npcs.First(n => n.IsAlive && n.Id != marina.Id);
        PlayerCombat.React(world, Ctx(world), marina, by, Now(world));
        Assert.Equal(CombatReaction.Flee, marina.Combat!.Reaction);
        Assert.NotNull(marina.Combat.Shaken);
        Assert.Equal(trip, home.Edit!.Trip); // a ida não mudou
        Assert.True(DailyCar.OnRoad(world, marina));
        run.Host.SetAccelerated(true);
        Until(run, () => home.Edit?.Trip is null);
        Assert.True(marina.IsAlive);
    }
}
