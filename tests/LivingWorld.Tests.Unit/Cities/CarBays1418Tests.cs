using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1418 e #1417: o carro para no meio-fio, alinhado à rua, sem tapar porta nem outro carro; anda pela rua; e quem vai a pé dá a volta nele. #1233: o carro que dá meia-volta não salta, e casa sem frente não tem carro.</summary>
public class CarBays1418Tests(CarBays1418Tests.Seen seen) : IClassFixture<CarBays1418Tests.Seen>
{
    /// <summary>Um mundo só por período para os testes desta classe que só olham o dia em que ele nasce: criar cada um custa segundos. Quem muda o mundo ou faz a hora passar abre o seu com <see cref="World"/>.</summary>
    public sealed class Seen
    {
        private readonly Dictionary<string, WorldState> _worlds = [];
        internal WorldState Of(string id) => _worlds.TryGetValue(id, out var world) ? world : _worlds[id] = World(id);
    }

    private const long Minute = 60_000;

    [ThreadStatic] internal static WorldClock? _clock; // o do último mundo aberto

    internal static WorldState World(string id, ulong? seed = null, Action<JsonObject>? edit = null)
    {
        string root = SandboxFixtures.RepoRoot();
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "periods", id + ".json")))!.AsObject();
        var packs = (node["Packs"] as JsonArray)?.Select(p => p!.ToString()).ToList() ?? [];
        node.Remove("Packs");
        if (seed is { } s) node["Seed"] = s;
        edit?.Invoke(node);
        var loaded = LivingWorld.Tests.Unit.Packs.PackFixtures.World(node.ToJsonString(), [.. packs.Select(pack => WorldPack.Parse(File.ReadAllText(Path.Combine(root, "scenarios", "packs", pack, "pack.json"))).Value!)]); // junto com todos os pacotes do período
        var world = loaded.World;
        world.AssignPacks([]);
        _clock = loaded.Clock;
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
        var world = seen.Of(id);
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

    // #1432: a lataria do carro (4,2 × 1,8 m em células de 1,5 m), medida aqui sem perguntar ao motor
    private const double Half = 1.4, Side = 0.6, Axle = 2 * 1.302 / 1.5;

    /// <summary>#1426: o tamanho do veículo desta casa em células, tirado do dado; antes de ela ter o seu, o do primeiro da frota.</summary>
    internal static (double Half, double Side, double Axle) SizeOf(WorldState world, long home) =>
        Vehicles.Of(HomeFreight.HaulOf(world)!, world.FindBuilding(new(home)))!.SizeM is var size ? (size![0] / 3, size[1] / 3, 2 * 0.31 * size[0] / 1.5) : default;

    internal readonly record struct Box(double X, double Y, double Cos, double Sin, double Half, double Side);

    internal static List<(double X, double Y)> LineOf(CarTrip trip) => [.. Enumerable.Range(0, trip.Route.Count).Select(trip.PointAt)];

    internal static Box CarAt(CellCoord cell, int headX, (double Half, double Side, double Axle)? size = null) => new(cell.X + 0.5, cell.Y + 0.5, headX != 0 ? 1 : 0, headX != 0 ? 0 : 1, size?.Half ?? Half, size?.Side ?? Side);

    /// <summary>O carro no ponto <paramref name="at"/> da linha: os dois eixos em cima dela.</summary>
    internal static Box CarOn(List<(double X, double Y)> line, double at, (double Half, double Side, double Axle)? size = null)
    {
        double axle = size?.Axle ?? Axle;
        var (a, b) = (On(at + axle), On(at - axle));
        double dx = a.X - b.X, dy = a.Y - b.Y, far = Math.Sqrt(dx * dx + dy * dy);
        return new((a.X + b.X) / 2, (a.Y + b.Y) / 2, dx / far, dy / far, size?.Half ?? Half, size?.Side ?? Side);
        (double X, double Y) On(double s)
        {
            int i = Math.Clamp((int)Math.Floor(s), 0, line.Count - 2);
            return (line[i].X + (line[i + 1].X - line[i].X) * (s - i), line[i].Y + (line[i + 1].Y - line[i].Y) * (s - i));
        }
    }

    internal static bool Cross(Box a, Box b)
    {
        foreach (var (c, s) in new[] { (a.Cos, a.Sin), (-a.Sin, a.Cos), (b.Cos, b.Sin), (-b.Sin, b.Cos) })
            if (Math.Abs((b.X - a.X) * c + (b.Y - a.Y) * s) >= Reach(a, c, s) + Reach(b, c, s) - 1e-9) return false;
        return true;
        static double Reach(Box o, double c, double s) => o.Half * Math.Abs(o.Cos * c + o.Sin * s) + o.Side * Math.Abs(-o.Sin * c + o.Cos * s);
    }

    /// <summary>Em que a lataria encosta no chão desta cidade; nulo se em nada.</summary>
    private static string? Touches(WorldState world, StreetNetwork streets, Box car)
    {
        for (int y = (int)car.Y - 4; y <= car.Y + 4; y++)
            for (int x = (int)car.X - 4; x <= car.X + 4; x++)
            {
                var cell = new CellCoord(x, y);
                if (!world.Map.TryGetCell(cell, out var ground) || !Cross(car, new(x + 0.5, y + 0.5, 1, 0, 0.5, 0.5))) continue;
                if (BuildingGroundIndex.Covering(world, cell) is { } house) return $"no prédio {house.Id.Value} em {cell}";
                if (StreetRoutes.YardOwnerAt(world, cell) is { } yard) return $"na cerca da casa {yard} em {cell}";
                if (ground.HasWater && !streets.Contains(cell)) return $"na água em {cell}";
                if (PlayerNature.TreeAt(world, cell) is { } tree && Cross(car, new(tree.FineX / 1000.0, tree.FineY / 1000.0, 1, 0, 0.1, 0.1))) return $"na árvore em {cell}";
                if (world.Ground?.Wells?.Any(w => w.X == x && w.Y == y) == true) return $"no poço em {cell}";
            }
        return null;
    }

    /// <summary>#1432: da vaga de cada casa a cada saída do mapa e a cada lugar de trabalho, a lataria inteira cabe a cada palmo do caminho, na curva também; e quase toda casa tem por onde sair.</summary>
    [Theory]
    [InlineData("sandbox-casal", 0)]
    [InlineData("campina-do-poente", 1)]
    [InlineData("altos-do-varal", 1)]
    [InlineData("bairro-das-horas", 2)]
    [InlineData("vale-da-brasa", 2)]
    public void The_whole_car_fits_along_every_road_it_takes(string id, int shut)
    {
        var world = seen.Of(id);
        Assert.InRange(ShutIn(world, id, atRest: true), 0, shut);
    }

    /// <summary>#1426: o mesmo com os onze modelos na rua, da bicicleta ao ônibus, um por casa: cada um só vai por onde o tamanho dele cabe, e todo modelo tem alguma casa de onde sai.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    public void Every_model_fits_along_the_roads_it_takes(string id)
    {
        var world = World(id);
        var fleet = HomeFreight.HaulOf(world)!.Fleet;
        int next = 0;
        foreach (var car in DailyCar.InCity(world, world.ActiveCities().First().Id))
            world.FindBuilding(new(car.Home))!.Vehicle = new LivingWorld.Domain.Objects.OwnedVehicle(fleet[next++ % fleet.Count], "5b7fa6", 0);
        world.TouchBuildings();
        ShutIn(world, id, atRest: false); // aqui o modelo é dado à força: o que não cabe na rua da casa fica em frente à porta e não sai
        var free = world.Buildings.Where(b => b.Vehicle is not null && CarBays.Leaves(world, b)).Select(b => b.Vehicle!.Model).Distinct().ToList();
        Assert.True(next > 0 && free.Count >= Math.Min(next, fleet.Count) - 2, $"{id}: só saem {string.Join(", ", free)}");
    }

    /// <summary>Quantas casas ficam sem saída, com a prova de que o veículo de cada uma não encosta em nada, da vaga a cada saída do mapa e a cada lugar de trabalho.</summary>
    private static int ShutIn(WorldState world, string id, bool atRest)
    {
        var city = world.ActiveCities().First();
        var streets = CityStreets.Of(world, city);
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First();
        var cars = DailyCar.InCity(world, city.Id);
        var ends = CarRoad.Exits(streets, world.Map.Width, world.Map.Height).Concat(world.Workplaces.Where(w => w.Building is not null).Select(w => HomeFreight.ShopFront(world, w).Park)).Distinct().ToList();
        int roads = 0;
        foreach (var car in cars)
        {
            var size = SizeOf(world, car.Home);
            var under = atRest || CarBays.For(world, world.FindBuilding(new(car.Home))!) is { Curb: true } ? Touches(world, streets, CarAt(car.Cell, car.HeadX, size)) : null;
            Assert.True(under is null, $"{id}: o carro da casa {car.Home}, na vaga, encosta {under}");
            foreach (var end in ends)
            {
                if (end == car.Cell || DailyCar.Road(world, npc, car.Cell, end, [], world.FindBuilding(new(car.Home))) is not { } way) continue;
                roads++;
                Assert.Equal(way.Line!.Count, way.Cells.Count);
                List<(double X, double Y)> line = [.. way.Line.Select(p => (p.X / 2.0, p.Y / 2.0))];
                for (double at = 0; at <= line.Count - 1; at += 0.1)
                {
                    var body = CarOn(line, at, size);
                    var what = Touches(world, streets, body);
                    Assert.True(what is null, $"{id}: o carro da casa {car.Home} ({world.FindBuilding(new(car.Home))!.Vehicle?.Model}, na vaga {car.Cell}), a caminho de {end}, em {at:0.0} de {line.Count - 1}, {body}, bate {what}");
                    foreach (var other in cars)
                        if (other.Home != car.Home && other.Cell != end) Assert.False(Cross(body, CarAt(other.Cell, other.HeadX, SizeOf(world, other.Home))), $"{id}: o carro da casa {car.Home}, a caminho de {end}, bate no da casa {other.Home}");
                }
            }
        }
        Assert.True(roads > cars.Count, $"{id}: {roads} caminhos");
        return cars.Count(c => !CarBays.Leaves(world, world.FindBuilding(new(c.Home))!));
    }

    /// <summary>#1417 e #1432 nas idas de verdade: em três dias, a caminhada até o carro (<c>CarTrip.Foot</c>) não pisa no carro de ninguém, e o carro não encosta em nada.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("campina-do-poente")]
    [InlineData("bairro-das-horas")]
    public void The_real_trips_of_three_days_touch_nothing(string id)
    {
        var world = World(id);
        var host = new LivingWorld.Simulation.Hosting.SimulationHost(new WorldHost(world, _clock!));
        host.SetAccelerated(true);
        var service = new PlayerService(new NoSink());
        var city = world.ActiveCities().First();
        var seen = new HashSet<(long, long)>();
        int walked = 0;
        long stop = world.CurrentDate.TotalMilliseconds + 3 * 24 * 60 * Minute;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            host.Cycle(service);
            foreach (var home in world.Buildings)
            {
                if (home.Edit?.Trip is not { } trip || !seen.Add((home.Id.Value, trip.OutMs))) continue;
                var streets = CityStreets.Of(world, city);
                var others = DailyCar.InCity(world, city.Id).Where(c => c.Home != home.Id.Value && (c.Trip is not { } t || !t.Off && DailyCar.Spot(t, world.CurrentDate.TotalMilliseconds) is null)).ToList();
                var under = others.SelectMany(c => Under(world, c)).ToHashSet();
                if (trip.Foot is { } foot)
                {
                    walked++;
                    Assert.DoesNotContain(foot.Skip(1), under.Contains);
                }
                var line = LineOf(trip);
                for (double at = 0; at <= line.Count - 1; at += 0.2)
                {
                    var body = CarOn(line, at, SizeOf(world, home.Id.Value));
                    var what = Touches(world, streets, body);
                    Assert.True(what is null, $"{id}: o carro da casa {home.Id.Value} bate {what}");
                    Assert.DoesNotContain(others, o => Cross(body, CarAt(o.Cell, o.HeadX, SizeOf(world, o.Home))));
                }
            }
        }
        Assert.True(seen.Count >= 12 && walked >= 6, $"{id}: {seen.Count} idas, {walked} com caminhada");
    }

    /// <summary>#1432: em dois dias de vida, a qualquer hora, dois carros parados (na vaga de casa, no trabalho ou onde alguém os deixou) nunca ficam a menos de 75 cm um do outro: entre eles se passa a pé.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void No_two_parked_cars_are_ever_bumper_to_bumper(string id)
    {
        var world = World(id);
        var host = new SimulationHost(new WorldHost(world, _clock!));
        host.SetAccelerated(true);
        var service = new PlayerService(new NoSink());
        var city = world.ActiveCities().First();
        var bad = new SortedSet<string>(StringComparer.Ordinal);
        for (long stop = world.CurrentDate.TotalMilliseconds + 2 * 24 * 60 * Minute; world.CurrentDate.TotalMilliseconds < stop; host.Cycle(service))
        {
            long now = world.CurrentDate.TotalMilliseconds;
            var parked = new List<(long Home, CellCoord Cell, Box Body)>();
            foreach (var car in DailyCar.InCity(world, city.Id))
            {
                if (car.Trip is not { } trip) parked.Add((car.Home, car.Cell, CarAt(car.Cell, car.HeadX, SizeOf(world, car.Home))));
                else if (DailyCar.InPark(trip, now)) parked.Add((car.Home, trip.Route[0], CarAt(trip.Route[0], HomeFreight.HeadingAt(world, world.FindBuilding(new(car.Home))!).X, SizeOf(world, car.Home))));
                else if (!trip.Off && DailyCar.Spot(trip, now) is null) parked.Add((car.Home, car.Cell, CarAt(car.Cell, car.HeadX, SizeOf(world, car.Home))));
            }
            for (int i = 0; i < parked.Count; i++)
                for (int j = i + 1; j < parked.Count; j++)
                    if (Cross(parked[i].Body with { Half = parked[i].Body.Half + 0.5, Side = parked[i].Body.Side + 0.5 }, parked[j].Body)) bad.Add($"casa {parked[i].Home} em {parked[i].Cell} e casa {parked[j].Home} em {parked[j].Cell}");
        }
        Assert.True(bad.Count == 0, $"{id}: {string.Join("; ", bad)}");
    }

    /// <summary>#1432: um carro largado perto da vaga do trabalho, sem estar bem em cima dela, também a ocupa: quem chega para onde a lataria não encosta nele, ou vai a pé.</summary>
    [Fact]
    public void Who_arrives_never_parks_against_a_car_left_beside_the_bay()
    {
        var world = World("campina-do-poente");
        var homes = DailyCar.InCity(world, world.ActiveCities().First().Id).Select(c => world.FindBuilding(new(c.Home))!).ToList();
        int moved = 0;
        foreach (var work in world.Workplaces.Where(w => w.Building is not null))
        {
            var park = HomeFreight.ShopFront(world, work).Park;
            if (DailyCar.BayAt(world, homes[0], work) != park) continue;
            homes[1].Edit = new HomeEdit { Car = new CarSpot(park.X + 1, park.Y + 1) };
            var left = DailyCar.InCity(world, homes[1].City).Single(c => c.Home == homes[1].Id.Value);
            var at = DailyCar.BayAt(world, homes[0], work);
            Assert.NotEqual(park, at);
            if (at is { } bay) Assert.False(Cross(CarAt(bay, HomeFreight.HeadingAt(world, world.Buildings.First(b => HomeFreight.FrontOf(world, b)?.Park == bay)).X, SizeOf(world, homes[0].Id.Value)), CarAt(left.Cell, left.HeadX, SizeOf(world, left.Home))));
            homes[1].Edit = null;
            moved++;
        }
        Assert.True(moved > 0);
    }

    private sealed class NoSink : IWorldEventSink { public void Record(WorldEvent evt) { } }

    /// <summary>#1417: quem foge do fogo também dá a volta nos carros, e nunca fica preso por causa deles: sem volta possível, passa.</summary>
    [Fact]
    public void Who_flees_a_fire_goes_around_the_cars_and_is_never_held_by_them()
    {
        var world = World("campina-do-poente");
        var city = world.ActiveCities().First();
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First(n => n.TravelLegTo is null);
        long now = world.CurrentDate.TotalMilliseconds;
        npc.ExitBuilding();
        npc.SetBodyTask(new LivingWorld.Domain.Population.BodyTask(LivingWorld.Simulation.Fire.FireCrew.Action, now, now + 10 * Minute));
        // foge-se dentro da própria cidade (a outra fica a quilômetros): na primeira, de toda porta a toda porta; nas demais, de cada porta às 24 mais perto
        List<CellCoord> DoorsOf(LivingWorld.Domain.Shared.CityId of) => world.Buildings.Where(b => b.City == of).Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        int crossed = 0;
        foreach (var town in world.ActiveCities())
        {
            var cars = DailyCar.InCity(world, town.Id).SelectMany(c => Under(world, c)).ToHashSet();
            var local = DoorsOf(town.Id);
            foreach (var from in local)
            {
                npc.MoveTo(from, world.CurrentDate.TotalHours);
                foreach (var to in town.Id == city.Id ? local : local.OrderBy(d => Math.Abs(d.X - from.X) + Math.Abs(d.Y - from.Y)).Take(25).ToList())
                {
                    if (from == to) continue;
                    var path = LivingWorld.Simulation.Fire.FireExit.RouteOf(world, npc, to)!;
                    Assert.Equal((from, to), (path[0], path[^1]));
                    if (LivingWorld.Simulation.Fire.FireExit.Path(world, npc, from, to).Skip(1).SkipLast(1).Any(cars.Contains)) crossed++;
                    Assert.DoesNotContain(path.Skip(1).SkipLast(1), cars.Contains);
                }
            }
        }
        Assert.True(crossed > 0, "nenhuma fuga passaria por cima de um carro: nada foi medido");

        // seis carros largados em volta de quem foge: não há por onde sair sem passar por um deles
        var streets = CityStreets.Of(world, city);
        var middle = streets.Cells.First(c => Enumerable.Range(-3, 7).All(y => Enumerable.Range(-3, 7).All(x => HomeFreight.Free(world, new(c.X + x, c.Y + y)) && !doors.Contains(new(c.X + x, c.Y + y)))));
        var homes = DailyCar.InCity(world, city.Id).Select(c => world.FindBuilding(new(c.Home))!).Take(6).ToList();
        foreach (var (home, (x, y, across)) in homes.Zip([(-1, -2, false), (1, -2, false), (-1, 2, false), (1, 2, false), (-2, 0, true), (2, 0, true)]))
            (home.Edit ??= new HomeEdit()).Car = new CarSpot(middle.X + x, middle.Y + y, across);
        world.CarsStray = null;
        npc.MoveTo(middle, world.CurrentDate.TotalHours);
        var escape = LivingWorld.Simulation.Fire.FireExit.RouteOf(world, npc, doors[0])!;
        Assert.Equal((middle, doors[0]), (escape[0], escape[^1]));
    }

    /// <summary>#1417: a volta comprida nos carros leva o tempo dela: ninguém chega na hora de antes andando o dobro. A curta não muda a hora.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("vale-da-brasa")]
    public void A_long_way_round_the_cars_takes_its_time(string id)
    {
        var world = seen.Of(id);
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        for (int d = 0; d < doors.Count; d++)
            for (int k = 0; k < doors.Count; k++)
            {
                var (from, to) = (doors[d], doors[k]);
                if (!Asked(world, from, to, d, k)) continue;
                var straight = TravelPose.PathOf(world, from, to);
                if (straight.Count < 3) continue;
                var round = CarWalk.Round(world, straight);
                double longer = StreetRoutes.Length(round) / StreetRoutes.Length(straight), time = CarWalk.Longer(world, straight);
                Assert.True(longer <= 4.0 / 3 ? time == 1 : Math.Abs(time - longer) < 1e-9, $"{id}: de {from} a {to}, {longer:F2} vezes o caminho em {time:F2} vezes o tempo");
            }
    }

    /// <summary>#164: a ida do crime e da busca a pé leva o mesmo que a de qualquer pessoa: a volta comprida nos carros também conta nela.</summary>
    [Fact]
    public void An_errand_on_foot_takes_as_long_as_any_walk_round_the_cars()
    {
        int rounded = 0;
        foreach (string id in new[] { "campina-do-poente", "altos-do-varal", "vale-da-brasa" })
        {
            var world = World(id);
            var npc = world.Npcs.First(n => n.IsAlive && n.ControllerId is null && world.CarrierOf(n.Id) is null);
            var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
            for (int d = 0; d < doors.Count; d++)
            {
                var from = doors[d];
                npc.MoveTo(from, world.CurrentDate.TotalHours);
                for (int k = 0; k < doors.Count; k++)
                {
                    var to = doors[k];
                    if (from == to || !Asked(world, from, to, d, k)) continue;
                    if (CarWalk.Longer(world, TravelPose.PathOf(world, from, to)) > 1) rounded++;
                    Assert.Equal(LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripMs(world, npc, from, to), LivingWorld.Simulation.Crime.Errands.WalkMs(world, npc, to));
                }
            }
        }
        Assert.True(rounded > 0, "nenhuma ida dá a volta comprida: nada foi medido");
    }

    internal static IReadOnlyList<CellCoord> Under(WorldState world, (long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip) car) =>
        HomeFreight.Covered(world, car.Cell, car.HeadX != 0 ? (1, 0) : (0, 1), car.HeadX != 0 ? (0, 1) : (1, 0), world.FindBuilding(new(car.Home)));

    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void Every_car_is_born_by_the_kerb_along_the_street_and_covers_no_door_yard_building_or_other_car(string id)
    {
        var world = seen.Of(id);
        int cars = 0;
        var doors = world.Buildings.Where(b => b.Position is not null).Select(b => PlayerGround.DoorOf(b)?.Doorstep).ToHashSet();
        var used = new HashSet<CellCoord>();
        foreach (var city in world.ActiveCities())
        {
            var streets = CityStreets.Of(world, city);
            foreach (var car in DailyCar.InCity(world, city.Id))
            {
                var cells = Under(world, car);
                bool street = streets.Contains(car.Cell); // na rua ou, com a rua estreita, na beira de terra rente a ela (#1432)
                Assert.All(cells, c => Assert.True(streets.Contains(c) == street && StreetRoutes.YardOwnerAt(world, c) is null && PlayerGround.At(world, c) is null && !doors.Contains(c), $"{id}: o carro da casa {car.Home}, em {car.Cell}, cobre {c}"));
                Assert.All(cells, c => Assert.True(used.Add(c), $"{id}: dois carros em {c}"));
                var (ax, ay) = (car.HeadX != 0 ? 1 : 0, car.HeadX != 0 ? 0 : 1);
                if (!street) Assert.True(cells.All(c => streets.Contains(new(c.X + ay, c.Y + ax))) || cells.All(c => streets.Contains(new(c.X - ay, c.Y - ax))), $"{id}: o carro da casa {car.Home} fica rente à rua");
                else Assert.True(streets.Contains(new(car.Cell.X + 2 * ax, car.Cell.Y + 2 * ay)) && streets.Contains(new(car.Cell.X - 2 * ax, car.Cell.Y - 2 * ay)), $"{id}: a rua segue adiante e atrás do carro da casa {car.Home}");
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
        var world = seed is null ? seen.Of(id) : World(id, seed);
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

    /// <summary>O chão que se alcança a pé de <paramref name="start"/> com estes carros parados: por dentro de nada, sobre a água só pela rua (a ponte), e cada passo vale para ir e para voltar.</summary>
    private static HashSet<CellCoord> Flood(WorldState world, CellCoord start, HashSet<CellCoord> parked)
    {
        var roads = world.ActiveCities().SelectMany(c => CityStreets.Of(world, c).Cells).ToHashSet();
        var seen = new HashSet<CellCoord> { start };
        var queue = new Queue<CellCoord>([start]);
        while (queue.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new CellCoord(at.X + dx, at.Y + dy) is var next && !seen.Contains(next) && world.Map.TryGetCell(next, out var ground) && (!ground.HasWater || roads.Contains(next)) && !parked.Contains(next)
                    && PlayerGround.At(world, next) is null && !StreetRoutes.FenceBetween(world, at, next) && !StreetRoutes.FenceBetween(world, next, at)) { seen.Add(next); queue.Enqueue(next); }
        return seen;
    }

    /// <summary>#1505: num mundo de várias cidades, de porta a porta são milhões de viagens de quilômetros. A vaga que fecha uma rua ou alonga um caminho se vê em volta dela: todo par a até 64
    /// células; de longe, e de uma cidade a outra, cada porta a um lugar em cada 97, nunca os mesmos. Com uma cidade só, todos os pares.</summary>
    private static bool Asked(WorldState world, CellCoord from, CellCoord to, int d, int k) =>
        world.Cities.Count == 1 || Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y)) <= 64 || (d * 31 + k) % 97 == 0;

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
        var world = seen.Of(id);
        var cars = world.ActiveCities().SelectMany(c => DailyCar.InCity(world, c.Id)).SelectMany(c => Under(world, c)).ToHashSet();
        var doors = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        var places = doors.Concat(world.Workplaces.Select(w => w.Location)).Concat(world.Buildings.Select(b => b.Position).OfType<CellCoord>()).Distinct().ToList();
        // #1505: alcançar é ligação, não par: se a inundação de uma porta, só por passos que valem nos dois sentidos, toca toda porta e todo lugar ao ar livre, todos os pares estão provados, de longe também
        var ground = Flood(world, doors[0], cars);
        Assert.All(places.Where(p => doors.Contains(p) || PlayerGround.At(world, p) is null), p => Assert.True(ground.Contains(p), $"{id}: a pé não se chega de {doors[0]} a {p}"));
        for (int d = 0; d < doors.Count; d++)
            for (int k = 0; k < places.Count; k++)
                foreach (var (from, to) in Asked(world, doors[d], places[k], d, k) ? new[] { (doors[d], places[k]), (places[k], doors[d]) } : [])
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

    /// <summary>#1418: a casa que usa o carro pela primeira vez ganha um registro de mudanças vazio, e isso não é obra: as vagas da cidade não se refazem por ele. Com um prédio a menos de pé, sim.</summary>
    [Fact]
    public void The_first_trip_of_a_car_does_not_make_every_bay_again()
    {
        var world = World("campina-do-poente");
        var homes = DailyCar.InCity(world, world.ActiveCities().First().Id).Select(c => world.FindBuilding(new(c.Home))!).Where(h => h.Edit is null).ToList();
        Assert.NotEmpty(homes);
        var lot = CarBays.Of(world);
        foreach (var home in homes) home.Edit = new HomeEdit();
        Building.TouchLayoutVersion(); // alguma obra em algum mundo: hora de conferir os prédios
        Assert.Same(lot, CarBays.Of(world));

        homes[0].Edit!.Touch(); // #1585: a parede mexida por dentro também não: por fora a casa é a mesma
        Building.TouchLayoutVersion();
        Assert.Same(lot, CarBays.Of(world));

        homes[0].Complete(world.CurrentDate.TotalHours + 10); // em obra, a casa não está de pé
        Assert.NotSame(lot, CarBays.Of(world));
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
        for (int d = 0; d < doors.Count; d++)
            for (int k = 0; k < doors.Count; k++)
            {
                var (from, to) = (doors[d], doors[k]);
                if (!Asked(world, from, to, d, k)) continue;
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

    /// <summary>#1585: o que uma casa já achou da saída do mapa serve às outras, e a resposta é a da busca inteira de cada uma; e a foto nova dos prédios, sem nada mudar por fora, dá as vagas de uma conta do zero.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    [InlineData("ladeira-das-andorinhas")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void Shared_ways_out_and_kept_bays_are_the_ones_of_a_search_from_scratch(string id)
    {
        var world = seen.Of(id);
        var lot = CarBays.Of(world)!;
        HashSet<CellCoord> nowhere = [new(-9, -9)]; // com um carro largado, mesmo fora do mapa, a busca não usa o que as outras acharam
        int asked = 0;
        foreach (var home in world.Buildings)
        {
            if (!lot.Of.TryGetValue(home.Id.Value, out var bay) || world.FindCity(home.City) is not { } city) continue;
            var (net, body) = (CityStreets.Of(world, city), CarGround.BodyOf(world, home)!.Value);
            if (CarRoad.Exits(net, world.Map.Width, world.Map.Height) is not { Length: > 0 } exits) continue;
            asked++;
            Assert.Equal(CarRoad.Find(world, net, lot, body, bay.At, bay.Axis, exits, null, nowhere, away: lot.Away(world, body, exits)) is not null, CarBays.Leaves(world, home));
        }
        Assert.NotEqual(0, asked);

        world.GroundCover = null;
        Assert.Same(lot, CarBays.Of(world));
        Assert.Equal(CarBays.Anew(world).Of, lot.Of);

        var unfinished = world.Buildings.First(b => lot.Of.ContainsKey(b.Id.Value));
        long done = unfinished.CompletedAtTick;
        unfinished.Complete(world.CurrentDate.TotalHours + 10);
        try { Assert.False(CarBays.Of(world)!.Of.ContainsKey(unfinished.Id.Value)); } // um prédio a menos de pé: conta nova
        finally { unfinished.Complete(done); }
        Assert.Equal(lot.Of, CarBays.Of(world)!.Of);
    }

    /// <summary>#1505: a um lugar longe e fora das ruas da cidade não há rua: a resposta sai na hora, em vez de procurar pelo mato entre uma cidade e outra.</summary>
    [Fact]
    public void A_place_far_from_every_street_of_the_city_is_refused_without_a_search()
    {
        var world = seen.Of("campina-do-poente");
        var city = world.ActiveCities().First();
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First();
        var (car, streets) = (DailyCar.InCity(world, city.Id)[0], CityStreets.Of(world, city));
        var places = world.Workplaces.Where(w => w.Building is not null).Select(w => HomeFreight.ShopFront(world, w).Park).Distinct().ToList();
        int Far(CellCoord c) => Math.Max(Math.Abs(c.X - car.Cell.X), Math.Abs(c.Y - car.Cell.Y));
        bool OnStreet(CellCoord c) => Enumerable.Range(0, 25).Any(k => streets.Contains(new(c.X + k % 5 - 2, c.Y + k / 5 - 2)));
        var off = places.Where(c => Far(c) is > 64 and < 384 && !OnStreet(c)).ToList();
        Assert.NotEmpty(off);
        int before = CarRoad.Pops;
        Assert.All(off, c => Assert.Null(DailyCar.Road(world, npc, car.Cell, c, [])));
        Assert.Equal(before, CarRoad.Pops);
        Assert.All(places.Where(c => c != car.Cell && Far(c) < 384 && OnStreet(c)), c => Assert.NotNull(DailyCar.Road(world, npc, car.Cell, c, [])));
    }

    /// <summary>De cada casa com carro a cada lugar de trabalho o carro vai pela rua, sai da vaga e entra na outra ao comprido.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    public void The_car_drives_on_the_street_and_parks_lengthwise(string id)
    {
        var world = seen.Of(id);
        var city = world.ActiveCities().First();
        var streets = CityStreets.Of(world, city);
        int roads = 0;
        foreach (var car in DailyCar.InCity(world, city.Id))
            foreach (var shop in world.Workplaces.Where(w => w.Building is not null))
            {
                var goal = HomeFreight.ShopFront(world, shop).Park;
                var bay = CarBays.For(world, world.FindBuilding(shop.Building!.Value)!);
                if (goal == car.Cell || bay is not { Curb: true } end || DailyCar.Road(world, world.AliveNpcIndex.LivingIn(city.Id).First(), car.Cell, goal, []) is not { } way) continue;
                int off = way.Cells.Count(c => !Beside(c) && Far(c, car.Cell) > 5 && Far(c, goal) > 5); // #1432: a vaga pode ser rente a ela, e a curva aberta pisa a beira
                if (off > 0) // a terra livre só vale onde, pela rua, o carro não cabe: barrada toda ela, não há caminho ou ele é o triplo
                {
                    var land = Enumerable.Range(0, world.Map.Width * world.Map.Height).Select(k => new CellCoord(k % world.Map.Width, k / world.Map.Width)).Where(c => !Beside(c) && Far(c, car.Cell) > 5 && Far(c, goal) > 5).ToHashSet();
                    var town = DailyCar.Search(world, world.AliveNpcIndex.LivingIn(city.Id).First(), car.Cell, goal, land);
                    Assert.True(town is null || town.Cells.Count > 3 * way.Cells.Count, $"{id}: {off} de {way.Cells.Count} pontos fora da rua de {car.Cell} a {goal}, e pela rua são {town?.Cells.Count}");
                }
                var road = way.Line!;
                var last = (road[^1].X - road[^2].X, road[^1].Y - road[^2].Y);
                Assert.True(last == end.Axis || last == (-end.Axis.X, -end.Axis.Y), $"{id}: entrou de lado na vaga {goal}");
                roads++;
            }
        Assert.True(roads >= 6, $"{id}: {roads} caminhos");

        bool Beside(CellCoord c) => Enumerable.Range(0, 9).Any(k => streets.Contains(new(c.X + k % 3 - 1, c.Y + k / 3 - 1)));
        static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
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
    public void A_home_withescapea_front_never_gets_the_time_of_the_car()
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
