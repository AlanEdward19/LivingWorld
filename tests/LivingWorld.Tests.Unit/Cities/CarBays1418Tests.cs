using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1418 e #1417: o carro para no meio-fio, alinhado à rua, sem tapar porta nem outro carro; anda pela rua; e quem vai a pé dá a volta nele. #1233: o carro que dá meia-volta não salta, e casa sem frente não tem carro.</summary>
public class CarBays1418Tests
{
    private const long Minute = 60_000;

    private static WorldState World(string id, ulong? seed = null)
    {
        string root = SandboxFixtures.RepoRoot();
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "periods", id + ".json")))!.AsObject();
        var packs = (node["Packs"] as JsonArray)?.Select(p => p!.ToString()).ToList() ?? [];
        node.Remove("Packs");
        if (seed is { } s) node["Seed"] = s;
        string json = node.ToJsonString();
        foreach (var pack in packs)
            json = WorldPackMerger.Apply(json, [WorldPack.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "packs", pack, "pack.json"))).Value!]).Value!.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        world.UsePlayers(null);
        return world;
    }

    /// <summary>A vaga é função do mundo, e não de quando se pergunta: quem perguntou antes de os quintais serem marcados vê depois a mesma vaga que um mundo aberto agora.</summary>
    [Theory]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void The_bays_do_not_depend_on_when_they_were_first_asked(string id)
    {
        var (early, late) = (World(id), World(id));
        long tick = early.Ground!.ObstacleTick;
        early.Ground.ObstacleTick = -1;
        var before = All(early);
        early.Ground.ObstacleTick = tick;
        Assert.Equal(All(late), All(early));
        Assert.NotEqual(before, All(early)); // os quintais mudam mesmo alguma vaga

        static List<CarBays.Bay?> All(WorldState world) => [.. world.Buildings.Select(b => CarBays.For(world, b))];
    }

    /// <summary>#1417: quem vai do posto, ou de casa, ao próprio carro, e quem volta dele, dá a volta no carro dos outros.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void The_walk_to_ones_own_car_and_back_goes_around_the_others(string id)
    {
        var world = World(id);
        var city = world.ActiveCities().First();
        var cars = DailyCar.InCity(world, city.Id).ToList();
        var parked = cars.SelectMany(c => Under(world, c)).ToHashSet();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)).Where(d => d is not null).Select(d => d!.Value.Doorstep).ToList();
        int walks = 0;
        foreach (var car in cars)
        {
            var home = world.FindBuilding(new(car.Home))!;
            var npc = world.AliveNpcIndex.LivingIn(city.Id).First(n => HomeLife.HomeOf(world, n) == home);
            var front = HomeFreight.FrontOf(world, home)!.Value;
            foreach (var door in doors)
            {
                if (DailyCar.ToCar(world, npc, door, home, front) is not { } foot) continue;
                walks++;
                const long Cell = 1000, Out = 10_000_000, Back = 20_000_000;
                var trip = new CarTrip(npc.Id.Value, Out, Back, Cell, door.X, door.Y, [front.Park, front.Park], true, foot, Cell);
                for (int i = 1; i <= foot.Count; i++)
                    foreach (long at in new[] { Out - i * Cell, Back + i * Cell - 1 })
                        Assert.False(DailyCar.BodySpot(trip, at) is { } spot && spot != door && parked.Contains(spot), $"{id}: de {door} ao carro da casa {car.Home} se passa por cima de um carro em {DailyCar.BodySpot(trip, at)}");
            }
        }
        Assert.True(walks > cars.Count * 3, $"{walks} caminhadas");
    }

    private static IReadOnlyList<CellCoord> Under(WorldState world, (long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip) car) =>
        HomeFreight.Covered(world, car.Cell, car.HeadX != 0 ? (1, 0) : (0, 1), car.HeadX != 0 ? (0, 1) : (1, 0));

    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void Every_car_is_born_by_the_kerb_along_the_street_and_covers_no_door_yard_building_or_other_car(string id)
    {
        var world = World(id);
        int cars = 0;
        var doors = world.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)?.Doorstep).ToHashSet();
        var used = new HashSet<CellCoord>();
        foreach (var city in world.ActiveCities())
        {
            var streets = CityStreets.Of(world, city);
            foreach (var car in DailyCar.InCity(world, city.Id))
            {
                var cells = Under(world, car);
                Assert.All(cells, c => Assert.True(streets.Contains(c) && PlayerGround.At(world, c) is null && !doors.Contains(c), $"{id}: o carro da casa {car.Home}, em {car.Cell}, cobre {c}"));
                Assert.All(cells, c => Assert.True(used.Add(c), $"{id}: dois carros em {c}"));
                var (ax, ay) = (car.HeadX != 0 ? 1 : 0, car.HeadX != 0 ? 0 : 1);
                Assert.True(streets.Contains(new(car.Cell.X + 2 * ax, car.Cell.Y + 2 * ay)) && streets.Contains(new(car.Cell.X - 2 * ax, car.Cell.Y - 2 * ay)), $"{id}: a rua segue adiante e atrás do carro da casa {car.Home}");
                Assert.True(streets.Contains(new(car.Cell.X + ay, car.Cell.Y + ax)) != streets.Contains(new(car.Cell.X - ay, car.Cell.Y - ax)), $"{id}: o carro da casa {car.Home} encosta numa beira só");
                cars++;
            }
        }
        Assert.True(cars >= 3, $"{id}: {cars} carros");
    }

    /// <summary>Nenhuma vaga cerca um pedaço de chão: com todos os carros parados, a pé se chega a tudo a que se chegava sem eles.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    [InlineData("vale-da-brasa", 2UL)]
    [InlineData("bairro-das-horas", 2UL)]
    public void No_parked_car_shuts_a_piece_of_ground(string id, ulong? seed = null)
    {
        var world = World(id, seed);
        var city = world.ActiveCities().First();
        var cars = DailyCar.InCity(world, city.Id).SelectMany(c => Under(world, c)).ToHashSet();
        var start = CityStreets.Of(world, city).Cells.First(c => !cars.Contains(c));
        var (before, after) = (Reach([]), Reach(cars));
        var shut = before.Except(after).Except(cars).ToHashSet();
        Assert.True(shut.Count == 0, $"{id}: {string.Join(' ', shut)} fechado por {string.Join(' ', DailyCar.InCity(world, city.Id).Where(c => Under(world, c).Any(u => shut.Any(s => Math.Abs(s.X - u.X) + Math.Abs(s.Y - u.Y) == 1))))}");

        HashSet<CellCoord> Reach(HashSet<CellCoord> parked)
        {
            var seen = new HashSet<CellCoord> { start };
            var queue = new Queue<CellCoord>([start]);
            while (queue.TryDequeue(out var at))
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (new CellCoord(at.X + dx, at.Y + dy) is var next && world.Map.TryGetCell(next, out var ground) && !ground.HasWater && !parked.Contains(next) && PlayerGround.At(world, next) is null
                        && !StreetRoutes.FenceBetween(world, at, next) && seen.Add(next)) queue.Enqueue(next);
            return seen;
        }
    }

    /// <summary>De toda porta se chega a pé a todo lugar com a vaga de cada carro ocupada: nenhuma vaga fecha uma rua estreita nem a saída de uma casa. Antes, dois carros em diagonal fechavam a rua do Altos do Varal.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void From_every_door_one_walks_everywhere_around_the_cars(string id)
    {
        var world = World(id);
        var cars = world.ActiveCities().SelectMany(c => DailyCar.InCity(world, c.Id)).SelectMany(c => Under(world, c)).ToHashSet();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        var places = doors.Concat(world.Workplaces.Select(w => w.Location)).Concat(world.Buildings.Select(b => b.Position).OfType<CellCoord>()).Distinct().ToList();
        foreach (var door in doors)
            foreach (var place in places)
                foreach (var (from, to) in new[] { (door, place), (place, door) })
                {
                    var straight = TravelPose.PathOf(world, from, to);
                    var path = CarWalk.Round(world, straight);
                    for (int i = 1; i < path.Count - 1; i++) Assert.False(cars.Contains(path[i]), $"{id}: de {from} a {to} se passa por cima do carro em {path[i]}");
                    if (!ReferenceEquals(path, straight)) Assert.All(path, c => Assert.True(BuildingGroundIndex.Covering(world, c) is not { } wall || straight.Contains(c) || PlayerGround.DoorOf(wall) is { } way && !straight.Contains(way.Doorstep), $"{id}: de {from} a {to} a volta atravessa a parede em {c}"));
                }
    }

    /// <summary>#1417: em 14 dias nenhuma ida a pé passa por cima de carro parado, e de cada rota não some nem a saída nem a chegada, nem há salto.</summary>
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_nobody_walks_through_a_parked_car(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var seen = new HashSet<(long, long)>();
        int walks = 0, round = 0;
        Live(run, 14, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            HashSet<CellCoord>? parked = null;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || to == npc.TravelOrigin || !seen.Add((npc.Id.Value, npc.ActionStartedAtMs))) continue;
                parked ??= DailyCar.InCity(world, world.Cities.First().Id).Where(c => c.Trip is not { } t || !t.Off && DailyCar.Spot(t, now) is null).SelectMany(c => Under(world, c)).ToHashSet();
                var path = TravelPose.TripPath(world, npc, to);
                Assert.Equal((npc.TravelOrigin, to), (path[0], path[^1]));
                for (int i = 1; i < path.Count; i++) Assert.True(Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)) <= 1, "salto na rota");
                Assert.DoesNotContain(path.Skip(1).SkipLast(1), parked.Contains);
                walks++;
                if (!ReferenceEquals(path, TravelPose.PathOf(world, npc.TravelOrigin, to))) round++;
            }
        });
        Assert.True(walks > 100, $"{walks} idas a pé");
        Assert.True(round > 0, "nenhuma ida precisou dar a volta: nada foi medido");
    }

    /// <summary>O carro largado no meio da rua também se contorna, e quando ele sai a rota volta a ser a de antes.</summary>
    [Fact]
    public void A_car_left_in_the_way_is_walked_around_while_it_is_there()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var home = HomeLife.HomeOf(world, run.Marina)!;
        var streets = CityStreets.Of(world, world.Cities.First());
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        foreach (var from in doors)
            foreach (var to in doors)
            {
                var before = CarWalk.Round(world, TravelPose.PathOf(world, from, to));
                if (before.Count < 16 || before[before.Count / 2] is var middle && !streets.Contains(middle)) continue;
                (home.Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, home, middle);
                world.CarsStray = null;
                var around = CarWalk.Round(world, TravelPose.PathOf(world, from, to));
                Assert.DoesNotContain(around, c => ParkedCars.Of(world, run.Marina).At(c));
                Assert.Equal((from, to), (around[0], around[^1]));
                home.Edit.Car = null;
                world.CarsStray = null;
                Assert.Same(before, CarWalk.Round(world, TravelPose.PathOf(world, from, to)));
                return;
            }
        Assert.Fail("nenhuma rota comprida pela rua");
    }

    /// <summary>De cada casa com carro a cada lugar de trabalho o carro vai pela rua, sai da vaga e entra na outra ao comprido.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    public void The_car_drives_on_the_street_and_parks_lengthwise(string id)
    {
        var world = World(id);
        var city = world.ActiveCities().First();
        var streets = CityStreets.Of(world, city);
        int roads = 0;
        foreach (var car in DailyCar.InCity(world, city.Id))
            foreach (var shop in world.Workplaces.Where(w => w.Building is not null))
            {
                var goal = HomeFreight.ShopFront(world, shop).Park;
                var bay = CarBays.For(world, world.FindBuilding(shop.Building!.Value)!);
                if (goal == car.Cell || bay is not { Curb: true } end || DailyCar.Road(world, world.AliveNpcIndex.LivingIn(city.Id).First(), car.Cell, goal, []) is not { } road) continue;
                Assert.All(road, c => Assert.True(streets.Contains(c), $"{id}: fora da rua em {c}"));
                var last = (road[^1].X - road[^2].X, road[^1].Y - road[^2].Y);
                Assert.True(last == end.Axis || last == (-end.Axis.X, -end.Axis.Y), $"{id}: entrou de lado na vaga {goal}");
                roads++;
            }
        Assert.True(roads >= 6, $"{id}: {roads} caminhos");
    }

    /// <summary>Quem vai para fora do mapa anda pela rua até a borda dele: antes o carro sumia no limite do bairro, às vezes na própria vaga.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_car_that_leaves_drives_to_the_edge_of_the_map()
    {
        var run = Couple(body: false, 7, 275);
        var trips = new HashSet<(long, long)>();
        Live(run, 14, w =>
        {
            foreach (var home in w.Buildings)
            {
                if (home.Edit?.Trip is not { Off: true, Lost: false } trip || !trips.Add((home.Id.Value, trip.OutMs))) continue;
                var end = trip.Route[^1];
                Assert.True(end.X == 0 || end.Y == 0 || end.X == w.Map.Width - 1 || end.Y == w.Map.Height - 1, $"o carro da casa {home.Id.Value} some em {end}");
                Assert.True(trip.HomeMs - trip.OutMs > 2 * (trip.Route.Count - 1) * trip.CellMs, "voltaria antes de sair do mapa");
            }
        });
        Assert.True(trips.Count >= 10, $"{trips.Count} saídas");
    }

    /// <summary>#1233: quem adoece ainda a caminho dá meia-volta ali: o carro anda de volta o que andou, sem salto.</summary>
    [Fact]
    public void Who_turns_back_on_the_way_drives_back_from_there()
    {
        var run = Couple(body: false, 18, 275);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        var item = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "day-trip");
        var home = HomeLife.HomeOf(world, marina)!;
        long now() => world.CurrentDate.TotalMilliseconds;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        for (int i = 0; home.Edit?.Trip is null; i++)
        {
            Assert.True(i < 5000, "nunca saiu");
            run.Host.Cycle(run.Service);
            if (marina.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, marina) && CriticalNeeds.AtHomeNow(world, marina)) PastimeOuting.Start(world, ctx, marina, item, 0, world.Rng.OneShot("t"), now());
        }
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        var trip = home.Edit!.Trip!;
        long half = trip.OutMs + (trip.Route.Count - 1) * trip.CellMs / 2;
        while (now() < half) run.Host.Cycle(run.Service);
        var before = DailyCar.PointOf(trip, now())!.Value;
        long gone = now() - (trip.OutMs - (trip.Foot?.Count ?? 0) * trip.FootCellMs);
        DailyCar.Reschedule(world, ctx, marina, now() + gone);
        var back = home.Edit.Trip!;
        for (int i = 0; now() < back.HomeMs; i++)
        {
            var at = DailyCar.PointOf(back, now())!.Value;
            Assert.True(Math.Max(Math.Abs(at.X - before.X), Math.Abs(at.Y - before.Y)) <= 2.0 * 250 / trip.CellMs, $"saltou de {before} a {at}");
            before = at;
            run.Host.Cycle(run.Service);
        }
        Assert.True(Math.Max(Math.Abs(before.X - 0.5 - trip.Route[0].X), Math.Abs(before.Y - 0.5 - trip.Route[0].Y)) <= 1, "chegou à vaga");
    }

    /// <summary>#1233: casa sem frente não tem vaga: a ida longe leva o tempo da caminhada, também a do turno.</summary>
    [Fact]
    public void A_home_without_a_front_never_gets_the_time_of_the_car()
    {
        var run = Couple(body: false, 10, 275);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.NotNull(DailyCar.GoMs(world, marina, 40 * Minute, 0, 30, now));
        Assert.True(DailyCar.CommuteMs(world, marina, 40 * Minute) < 40 * Minute || CareerWork.CommuteMsOf(world, marina, CareerWork.CatalogOf(world)!.Find("ensino")!, 2) <= 12 * Minute); // perto, o turno já é a pé
        var home = HomeLife.HomeOf(world, marina)!;
        typeof(Building).GetProperty(nameof(Building.Position))!.SetValue(home, null);
        Assert.Null(HomeFreight.FrontOf(world, home));
        Assert.Null(DailyCar.GoMs(world, marina, 40 * Minute, 0, 30, now));
        Assert.Equal(40 * Minute, DailyCar.CommuteMs(world, marina, 40 * Minute));
    }
}
