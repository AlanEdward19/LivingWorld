using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.CarBays1418Tests;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1418: todo carro que anda desvia ou para diante de carro parado, seja quem for que dirige; a rota guardada segue o chão de agora; e quem não tem por onde sair de carro vai no tempo de quem anda.</summary>
public class CarsInTheWay1418Tests
{
    private const long Minute = 60_000;

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static void AtTheWheel(WorldState world, Npc npc, Building home) =>
        npc.SetBodyTask(new BodyTask(HomeFreight.DriveAction, Now(world), Now(world) + 10 * Minute) { Building = home.Id.Value });

    /// <summary>Da vaga de cada casa à loja e de volta, quem dirige à mão (o jogador, ou quem busca um móvel) não passa por cima do carro de ninguém.</summary>
    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("campina-do-poente")]
    [InlineData("altos-do-varal")]
    [InlineData("bairro-das-horas")]
    [InlineData("vale-da-brasa")]
    public void Who_drives_by_hand_goes_around_the_cars_in_the_bays(string id)
    {
        var world = CarBays1418Tests.World(id);
        var city = world.ActiveCities().First();
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First(n => n.BodyTask is null);
        npc.ExitBuilding();
        var shops = world.Workplaces.Where(w => w.Building is not null).Select(w => HomeFreight.ShopFront(world, w).Park).Distinct().ToList();
        int trips = 0, across = 0, held = 0;
        foreach (var car in DailyCar.InCity(world, city.Id))
        {
            var home = world.FindBuilding(new(car.Home))!;
            foreach (var (from, to) in shops.SelectMany(s => new[] { (car.Cell, s), (s, car.Cell) }))
            {
                if (from == to) continue;
                npc.SetBodyTask(null);
                var free = PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c), blocked: null);
                AtTheWheel(world, npc, home);
                var others = DailyCar.InCity(world, city.Id).Where(c => c.Home != car.Home).SelectMany(c => Under(world, c)).ToHashSet();
                trips++;
                if (free?.Any(others.Contains) == true) across++;
                if (PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c)) is not { } way) { held++; continue; }
                Assert.DoesNotContain(way, others.Contains);
                Assert.Equal(to, way[^1]); // a vaga da loja e a de casa estão livres: chega a elas
            }
        }
        Assert.True(trips > 0 && across > 0, $"{id}: {across} de {trips} passariam por cima de um carro: nada foi medido");
        Assert.True(held * 20 <= trips, $"{id}: {held} de {trips} ficaram sem caminho");
    }

    /// <summary>O carro do jogador (<c>drive:shop</c>) com o de um vizinho largado no caminho e outro na vaga da loja: contorna o primeiro e para livre, sem encostar no segundo.</summary>
    [Fact]
    public void The_car_driven_to_the_shop_goes_around_a_car_left_on_the_way_and_stops_beside_the_one_in_the_bay()
    {
        var run = Couple(body: false, 10, 275);
        run.Host.Cycle(run.Service);
        var (world, npc) = (run.World, run.Rafael);
        var home = HomeLife.HomeOf(world, npc)!;
        npc.SetBodyTask(null);
        npc.ExitBuilding();
        var start = HomeFreight.CarCell(world, home);
        npc.MoveTo(start, world.CurrentDate.TotalHours);
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        var bay = HomeFreight.ShopFront(world, shop).Park;
        var way = PlayerWalk.Route(world, npc, 0, start, bay, c => PlayerGround.At(world, c), blocked: null)!;
        var others = DailyCar.InCity(world, home.City).Where(c => c.Home != home.Id.Value).Select(c => world.FindBuilding(new(c.Home))!).Take(2).ToList();
        (others[0].Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, others[0], way[way.Count / 2]);
        (others[1].Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, others[1], bay);
        world.CarsStray = null;
        world.TouchBuildings();

        var drive = HomeCommands.Apply(world, Ctx(world), npc, home.Id.Value, "drive:shop");
        Assert.True(drive.IsSuccess, drive.Error);
        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        long stop = Now(world) + 10 * Minute;
        while (npc.BodyTask is { Action: HomeFreight.DriveAction })
        {
            Assert.True(Now(world) < stop, "nunca chegou");
            Assert.DoesNotContain(PlayerGround.PoseOf(world, npc), others.SelectMany(o => HomeFreight.Covered(world, new(o.Edit!.Car!.X, o.Edit.Car.Y), HomeFreight.HeadingAt(o), (HomeFreight.HeadingAt(o).Y, HomeFreight.HeadingAt(o).X))));
            run.Host.Cycle(run.Service);
        }
        var mine = DailyCar.InCity(world, home.City).Single(c => c.Home == home.Id.Value);
        Assert.NotEqual(start, mine.Cell);
        Assert.All(DailyCar.InCity(world, home.City).Where(c => c.Home != home.Id.Value && c.Trip is null), o => Assert.False(Cross(CarAt(mine.Cell, mine.HeadX), CarAt(o.Cell, o.HeadX)), $"parou em cima do carro da casa {o.Home}"));
    }

    /// <summary>Alguém da casa foi buscar a poltrona de carro e chegou a <paramref name="use"/>.</summary>
    private static (Run Run, Npc Who, Building Home, int Seq) Fetching(string use)
    {
        var run = Couple(body: false, startHour: 16, seed: 4226);
        var world = run.World;
        int seq = NpcFetchesFurniture422Tests.BuyAsPlan(world, run.Marina, "armchair").Seq;
        var couple = new[] { run.Marina, run.Rafael };
        Npc? who = null;
        for (int i = 0; (who = couple.FirstOrDefault(n => n.BodyTask is { Action: HomeFreight.DriveAction } task && task.Use == use)) is null; i++)
        {
            Assert.True(i < 60_000, $"ninguém chegou a {use}");
            if (couple.Any(HomeHaulTrip.IsAway)) { run.Host.SetAccelerated(false); run.Host.SetManualDelta(250); }
            run.Host.Cycle(run.Service);
        }
        return (run, who, NpcFetchesFurniture422Tests.HomeOf(world, who), seq);
    }

    /// <summary>Montes de entulho em volta de <paramref name="middle"/>: ninguém entra nem sai dali.</summary>
    private static List<MineCut> Heaps(WorldState world, CellCoord middle)
    {
        var ledger = world.MineBook();
        var heaps = new List<MineCut>();
        for (int k = 0; k < 9; k++)
        {
            if (k == 4) continue;
            heaps.Add(new MineCut { X = -100 - k, Y = -100, Shaft = true, SpoilX = middle.X + k % 3 - 1, SpoilY = middle.Y + k / 3 - 1, SpoilCells = 1, SpoilLitres = 1 });
            ledger.Add(ledger.Open(1), heaps[^1]);
        }
        return heaps;
    }

    private static void Level(List<MineCut> heaps)
    {
        foreach (var heap in heaps) heap.SpoilLitres = 0;
    }

    /// <summary>A rua fecha em volta de quem dirige até a loja: ele pede a entrega e a poltrona chega. Antes, desistia e saía de novo a cada olhada do plano, para sempre.</summary>
    [Fact]
    public void Who_finds_the_street_shut_on_the_way_to_the_shop_asks_for_delivery()
    {
        var (run, who, home, seq) = Fetching("drive-go");
        var world = run.World;
        who.CreditWallet(new Money(100)); // a taxa da entrega
        string? why = null;
        for (bool shut = false; !shut;)
        {
            Assert.True(who.BodyTask is { Use: "drive-go" }, $"chegou à loja antes de a rua fechar: {why}");
            var (at, goal) = (who.CurrentLocation, new CellCoord(who.BodyTask!.CellX, who.BodyTask.CellY));
            foreach (var middle in new[] { goal, at })
            {
                if (shut || Math.Max(Math.Abs(at.X - goal.X), Math.Abs(at.Y - goal.Y)) <= 2) continue;
                var heaps = Heaps(world, middle);
                var order = HomeCommands.Check(world, who, home.Id.Value, $"deliver:{seq}"); // quem entrega ainda passa?
                why = order.Error;
                shut = order.IsSuccess && PlayerWalk.Route(world, who, 0, at, goal, c => PlayerGround.At(world, c)) is null;
                if (!shut) Level(heaps);
            }
            run.Host.Cycle(run.Service);
        }
        for (int i = 0; HomeHaulTrip.IsAway(who); i++)
        {
            Assert.True(i < 200, "ainda na ida");
            run.Host.Cycle(run.Service);
        }
        var parcel = HomeFreight.Find(home, seq);
        Assert.True(parcel is { Where: "courier", Fetcher: null }, $"{parcel}: {HomeCommands.Check(world, who, home.Id.Value, $"deliver:{seq}").Error}");
    }

    /// <summary>Com a loja cercada e sem dinheiro para a taxa, a casa desiste por hoje; com o dinheiro, a entrega é pedida sem ninguém sair.</summary>
    [Fact]
    public void Without_money_for_the_delivery_the_house_gives_up_for_the_day_and_asks_for_it_when_it_has_the_money()
    {
        var (run, who, home, seq) = Fetching("drive-go");
        var (world, couple) = (run.World, new[] { run.Marina, run.Rafael });
        long day = world.Calendar.HoursPerDay * 60 * Minute, today = Now(world) / day;
        void Broke() { foreach (var n in couple) n.TryDebitWallet(n.Wallet); }
        Heaps(world, new CellCoord(who.BodyTask!.CellX, who.BodyTask.CellY)); // a vaga da loja
        var door = Heaps(world, PlayerGround.DoorOf(HomeFreight.ShopBuilding(world, HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!)!)!.Value.Doorstep); // e a porta: outra vaga não resolve
        Broke();
        for (int i = 0; HomeHaulTrip.IsAway(who); i++)
        {
            Assert.True(i < 20_000, "ainda na ida");
            run.Host.Cycle(run.Service);
            Broke();
        }
        Assert.Equal("shop", HomeFreight.Find(home, seq)!.Where);

        run.Host.SetAccelerated(true);
        while (Now(world) / day == today)
        {
            Assert.Null(HomeFreight.Find(home, seq)!.Fetcher); // ninguém sai de novo hoje
            run.Host.Cycle(run.Service);
            Broke();
        }
        Level(door); // quem entrega precisa sair
        for (long stop = Now(world) + day; HomeFreight.Find(home, seq) is { Where: "shop" };)
        {
            Assert.True(Now(world) < stop, "com o dinheiro, não pediu a entrega");
            foreach (var n in couple) if (n.Wallet.Amount < 100) n.CreditWallet(new Money(100));
            run.Host.Cycle(run.Service);
        }
        Assert.NotEqual(0, HomeFreight.Find(home, seq)?.Courier ?? 1);
    }

    /// <summary>Largaram um carro na vaga de casa enquanto alguém buscava a poltrona: o da casa para ao lado, e volta a servir assim que ela abre. Antes, ninguém mais o usava.</summary>
    [Fact]
    public void The_car_that_stopped_beside_its_taken_bay_is_still_the_car_of_the_house()
    {
        var (run, who, home, seq) = Fetching("drive-back");
        var world = run.World;
        var park = HomeFreight.FrontOf(world, home)!.Value.Park;
        var other = world.FindBuilding(new(DailyCar.InCity(world, home.City).First(c => c.Home != home.Id.Value && c.Trip is null).Home))!;
        void Leave(CarSpot? spot)
        {
            (other.Edit ??= new HomeEdit()).Car = spot;
            world.CarsStray = null;
            other.Edit.Touch();
            world.TouchBuildings();
        }
        Leave(CarBays.SpotAt(world, other, park));
        for (int i = 0; HomeHaulTrip.IsAway(who); i++)
        {
            Assert.True(i < 20_000, "não voltou");
            run.Host.Cycle(run.Service);
        }
        Assert.NotNull(home.Edit!.Car);
        Assert.NotEqual(park, HomeFreight.CarCell(world, home));
        home.Edit.Parcels.RemoveAll(p => p.Seq == seq); // só o carro está em questão
        long? Go() => DailyCar.GoMs(world, who, 120 * Minute, 0, 30, Now(world));
        Assert.Null(Go()); // a vaga está tomada

        Leave(null);
        Assert.NotNull(Go());
        DailyCar.Depart(world, Ctx(world), who, null, Go()!.Value, Now(world) + 120 * Minute, Now(world));
        Assert.NotNull(home.Edit.Trip);
        Assert.Null(home.Edit.Car);
        Assert.Equal(park, home.Edit.Trip!.Route[0]);
    }

    /// <summary>Troca o calçamento de todo o chão fora da rua: o que uma obra acaba e o desgaste come, de uma vez.</summary>
    private static void Repave(WorldState world)
    {
        var streets = CityStreets.Of(world, world.ActiveCities().First());
        for (int k = 0; k < world.Map.Width * world.Map.Height; k++)
            if (!streets.Contains(new CellCoord(k % world.Map.Width, k / world.Map.Width)))
                world.Ground!.SetPaving(k, world.Ground.PavingAt(k) == GroundSurface.None && k % 3 != 0 ? GroundSurface.Stone : GroundSurface.None, 1000);
    }

    /// <summary>A rota guardada não sobrevive à obra de rua: o mundo que já a conhecia acha a mesma que um mundo aberto agora.</summary>
    [Theory]
    [InlineData("campina-do-poente", false)] // #1369: ali toda casa e todo lugar perto têm rua desenhada, e a obra no terreno não muda caminho nenhum
    [InlineData("altos-do-varal", true)]
    [InlineData("bairro-das-horas", true)]
    [InlineData("sandbox-casal", true)]
    public void A_finished_street_work_changes_the_known_road_as_in_a_world_just_opened(string id, bool changes)
    {
        var (known, fresh) = (CarBays1418Tests.World(id), CarBays1418Tests.World(id));
        var before = Roads(known);
        Repave(known);
        Repave(fresh);
        var after = Roads(known);
        Assert.Equal(Roads(fresh), after);
        if (changes) Assert.NotEqual(before, after); // o calçamento muda mesmo alguma rota
    }

    private static List<string> Roads(WorldState world)
    {
        var city = world.ActiveCities().First();
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First();
        return [.. DailyCar.InCity(world, city.Id).Take(4).SelectMany(c => world.Workplaces.Where(w => w.Building is not null).Take(6).Select(w => HomeFreight.ShopFront(world, w).Park).Where(p => p != c.Cell)
            .Select(p => DailyCar.Road(world, npc, c.Cell, p, []) is { } way ? string.Join(" ", way.Cells) : "-"))];
    }

    /// <summary>Um dia de idas, a obra acaba, carros saem, e o mundo salvo e reaberto logo antes faz as mesmas rotas e vive o dia seguinte igual ao que ficou aberto.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void After_a_street_work_the_reopened_world_lives_the_same_day()
    {
        var world = CarBays1418Tests.World("campina-do-poente");
        var clock = _clock!;
        clock.Run(world, 24);
        Roads(world); // as ruas que ele já conhecia
        Repave(world);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        reopened.UsePlayers(null);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.True(Leave(world) >= 3);
        Leave(reopened);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        for (int hour = 0; hour < 24; hour++)
        {
            clock.Run(world, 1);
            new WorldClock(clock.Systems, clock.MaxIterationsPerTick).Run(reopened, 1);
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        }
    }

    /// <summary>Um morador de cada uma das primeiras casas sai de carro para um lugar de trabalho.</summary>
    private static int Leave(WorldState world)
    {
        int left = 0;
        var works = world.Workplaces.Where(w => w.Building is not null).Take(4).ToList();
        foreach (var car in DailyCar.InCity(world, world.ActiveCities().First().Id).Where(c => c.Trip is null).Take(4).ToList())
        {
            var npc = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => HomeLife.HomeOf(world, n)?.Id.Value == car.Home);
            DailyCar.Depart(world, Ctx(world), npc, works[left % works.Count], 20 * Minute, Now(world) + 120 * Minute, Now(world));
            if (world.FindBuilding(new(car.Home))!.Edit?.Trip is not null) left++;
        }
        return left;
    }

    /// <summary>Com os carros largados fechando a rua, a conta da ida já é a de quem anda: ninguém some e chega em minutos.</summary>
    [Fact]
    public void Who_has_no_way_out_by_car_gets_the_time_of_who_walks()
    {
        var world = CarBays1418Tests.World("campina-do-poente");
        var city = world.ActiveCities().First();
        long now = Now(world), walk = 40 * Minute;
        var exits = CarRoad.Exits(CityStreets.Of(world, city), world.Map.Width, world.Map.Height);
        int shut = 0;
        foreach (var npc in world.AliveNpcIndex.LivingIn(city.Id).ToList())
        {
            if (HomeLife.HomeOf(world, npc) is not { } home || DailyCar.GoMs(world, npc, walk, 0, 30, now) is null) continue;
            var park = HomeFreight.FrontOf(world, home)!.Value.Park;
            var left = new List<Building>();
            foreach (var other in DailyCar.InCity(world, city.Id).Where(c => c.Home != home.Id.Value).Select(c => world.FindBuilding(new(c.Home))!))
            {
                if (Way() is not { } way) break;
                (other.Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, other, way.Cells[Math.Min(way.Cells.Count - 1, 8)]);
                world.CarsStray = null;
                left.Add(other);
            }

            if (Way() is null)
            {
                shut++;
                Assert.Null(DailyCar.GoMs(world, npc, walk, 0, 30, now));
                Assert.Equal(walk, DailyCar.CommuteMs(world, npc, walk));
                var last = left[^1].Edit!; // #1426: o último a fechar a rua sai dali, no mesmo instante e com os outros largados: a resposta muda junto
                (var spot, last.Car) = (last.Car, null);
                world.CarsStray = null;
                Assert.NotNull(DailyCar.GoMs(world, npc, walk, 0, 30, now));
                last.Car = spot;
                world.CarsStray = null;
                Assert.Null(DailyCar.GoMs(world, npc, walk, 0, 30, now));
            }
            foreach (var other in left) other.Edit!.Car = null;
            world.CarsStray = null;
            Assert.NotNull(DailyCar.GoMs(world, npc, walk, 0, 30, now)); // a rua abriu: vai de carro de novo
            if (shut >= 3) break;

            DailyCar.Way? Way() => exits.Select(e => DailyCar.Road(world, npc, park, e, DailyCar.Parked(world, home))).FirstOrDefault(w => w is not null);
        }
        Assert.True(shut > 0, "nenhuma rua fechou: nada foi medido");
    }

    /// <summary>#1426: com um carro largado na cidade, perguntar de novo no mesmo instante se o da casa sai não refaz a lista de carros (cada loja e cada hora de acordar pergunta); com outro largado, pergunta de novo.</summary>
    [Fact]
    public void Asking_again_in_the_same_instant_does_not_look_at_every_car_again()
    {
        var world = CarBays1418Tests.World("campina-do-poente");
        var city = world.ActiveCities().First();
        long now = Now(world), walk = 40 * Minute;
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First(n => HomeLife.HomeOf(world, n) is not null && DailyCar.GoMs(world, n, walk, 0, 30, now) is not null);
        var home = HomeLife.HomeOf(world, npc)!;
        foreach (var other in DailyCar.InCity(world, city.Id).Where(c => c.Home != home.Id.Value).Select(c => world.FindBuilding(new(c.Home))!)) // o primeiro com chão a três células da vaga
        {
            var park = HomeFreight.FrontOf(world, other)!.Value.Park;
            (other.Edit ??= new HomeEdit()).Car = new CarSpot(park.X + 3, park.Y + 3);
            world.CarsStray = null;
            if (CarWalk.AnyStray(world)) break;
            other.Edit.Car = null;
        }

        Assert.True(CarWalk.AnyStray(world), "nenhum carro ficou largado: nada foi medido");

        var first = DailyCar.GoMs(world, npc, walk, 0, 30, now);
        long list = Spent(() => DailyCar.InCity(world, city.Id)), again = Spent(() => Assert.Equal(first, DailyCar.GoMs(world, npc, walk, 0, 30, now)));
        Assert.True(again < list, $"perguntar de novo alocou {again} bytes, e a lista de carros da cidade são {list}");

        static long Spent(Action ask)
        {
            ask(); // a primeira vez compila
            long before = GC.GetAllocatedBytesForCurrentThread();
            ask();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    /// <summary>Marina saiu de carro a passeio e já chegou onde ia.</summary>
    private static (Run Run, Building Home, CarTrip Trip) DayTrip()
    {
        var run = Couple(body: false, 18, 275);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        var item = HomePlan.Of(world)!.Pastimes!.Items.Single(i => i.Id == "day-trip");
        var home = HomeLife.HomeOf(world, marina)!;
        for (int i = 0; home.Edit?.Trip is null; i++)
        {
            Assert.True(i < 5000, "nunca saiu");
            run.Host.Cycle(run.Service);
            if (marina.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && !CareerWork.IsAway(world, marina) && CriticalNeeds.AtHomeNow(world, marina)) PastimeOuting.Start(world, Ctx(world), marina, item, 0, world.Rng.OneShot("t"), Now(world));
        }
        var trip = home.Edit!.Trip!;
        long leg = (trip.Route.Count - 1) * trip.CellMs;
        while (Now(world) < trip.OutMs + leg) run.Host.Cycle(run.Service);
        return (run, home, trip);
    }

    /// <summary>Ergueram um prédio na rua por onde o carro veio: ele volta por outra, à vaga e na hora, sem passar por dentro da parede.</summary>
    [Fact]
    public void The_way_back_goes_around_what_was_built_on_it_meanwhile()
    {
        var (run, home, trip) = DayTrip();
        var world = run.World;
        var middle = trip.Route[trip.Route.Count / 2];
        var moved = world.Buildings.Last(b => b.Id != home.Id && b.Position is not null && world.Workplaces.All(w => w.Building != b.Id));
        typeof(Building).GetProperty(nameof(Building.Position))!.SetValue(moved, new CellCoord(middle.X - 1, middle.Y - 1));
        Building.TouchLayoutVersion();
        world.TouchBuildings();
        Assert.Contains(trip.Route, c => BuildingGroundIndex.Covered(world, c));

        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        int seen = 0;
        while (home.Edit!.Trip is { } back)
        {
            Assert.True(Now(world) < trip.HomeMs + 10 * Minute, "não voltou");
            if (Now(world) >= back.HomeMs - (back.Route.Count - 1) * back.CellMs && DailyCar.Spot(back, Now(world)) is { } at)
            {
                seen++;
                Assert.False(BuildingGroundIndex.Covered(world, at), $"o carro volta por dentro do prédio em {at}");
                Assert.Equal(HomeFreight.FrontOf(world, home)!.Value.Park, back.Route[0]);
                Assert.Equal(trip.HomeMs, back.HomeMs);
            }
            run.Host.Cycle(run.Service);
        }
        Assert.True(seen > 0, "a volta não foi vista");
    }

    /// <summary>Largaram um carro na rua por onde ela veio: a volta faz outro caminho, à vaga e na hora, sem passar por cima dele.</summary>
    [Fact]
    public void The_way_back_goes_around_a_car_left_on_the_way_back()
    {
        var (run, home, trip) = DayTrip();
        var world = run.World;
        var other = world.FindBuilding(new(DailyCar.InCity(world, home.City).First(c => c.Home != home.Id.Value && c.Trip is null).Home))!;
        (other.Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, other, trip.Route[trip.Route.Count / 2]);
        world.CarsStray = null;
        other.Edit.Touch();
        world.TouchBuildings();
        var left = HomeFreight.Covered(world, new(other.Edit.Car!.X, other.Edit.Car.Y), HomeFreight.HeadingAt(other), (HomeFreight.HeadingAt(other).Y, HomeFreight.HeadingAt(other).X)).ToHashSet();
        Assert.Contains(trip.Route, left.Contains);

        run.Host.SetAccelerated(false);
        run.Host.SetManualDelta(250);
        int seen = 0;
        while (home.Edit!.Trip is { } back)
        {
            Assert.True(Now(world) < trip.HomeMs + 10 * Minute, "não voltou");
            if (Now(world) >= back.HomeMs - (back.Route.Count - 1) * back.CellMs && DailyCar.Spot(back, Now(world)) is { } at)
            {
                seen++;
                Assert.DoesNotContain(at, left);
                Assert.Equal(trip.HomeMs, back.HomeMs);
            }
            run.Host.Cycle(run.Service);
        }
        Assert.True(seen > 0, "a volta não foi vista");
    }

    /// <summary>Quem corre do vendaval por cima da cerca também dá a volta nos carros, no motor como na tela.</summary>
    [Fact]
    public void Who_runs_from_the_gale_goes_around_the_cars_in_the_engine_too()
    {
        var world = CarBays1418Tests.World("campina-do-poente", edit: node =>
        {
            var climate = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!["Climate"]!.DeepClone();
            climate["Weather"]!["LatitudeDeg"] = 21;
            climate["Weather"]!["Planet"]!["Atmosphere"] = new JsonObject { ["Storms"] = new JsonObject { ["TropicalSeedsPerDay"] = 0.5, ["Gale"] = new JsonObject() } };
            node["Climate"] = climate;
        });
        var city = world.ActiveCities().First();
        var parked = DailyCar.InCity(world, city.Id).SelectMany(c => Under(world, c)).ToHashSet();
        var npc = world.AliveNpcIndex.LivingIn(city.Id).First(n => n.TravelLegTo is null && n.TravelFrom is null);
        world.GaleDay = new Gales.DayWind(world.CurrentDate.TotalHours / world.Calendar.HoursPerDay, [.. Enumerable.Repeat(40.0, world.Calendar.HoursPerDay + 8)]);
        Assert.True(Gales.Hurts(world, world.CurrentDate.TotalHours));
        npc.ExitBuilding();
        npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Travel, Now(world));
        var ends = world.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().ToList();
        var starts = Enumerable.Range(0, world.Map.Width * world.Map.Height).Select(k => new CellCoord(k % world.Map.Width, k / world.Map.Width))
            .Where(c => StreetRoutes.YardOwnerAt(world, c) is not null && HomeFreight.Free(world, c)).Where((_, i) => i % 7 == 0).ToList(); // o quintal cercado
        int crossed = 0, ran = 0, held = 0;
        foreach (var from in starts)
        {
            npc.MoveTo(from, world.CurrentDate.TotalHours);
            foreach (var to in ends)
            {
                npc.SetTravelLeg(to, Now(world) + 10 * Minute);
                if (Escape.FromTheGale(world, npc, from, to) is not { } run) continue;
                ran++;
                if (!run.Cells.Skip(1).SkipLast(1).Any(parked.Contains)) continue;
                crossed++;
                var path = FireExit.RouteOf(world, npc, to)!;
                Assert.Equal((from, to), (path[0], path[^1]));
                Assert.Equal(CarWalk.Round(world, run.Cells), path); // o que a tela já mostrava
                if (path.Skip(1).SkipLast(1).Any(parked.Contains)) held++;
            }
        }
        Assert.True(held == 0, $"{held} de {crossed} corridas ainda passam por cima de um carro");
        Assert.True(crossed > 0, $"nenhuma das {ran} corridas passaria por cima de um carro: nada foi medido");
    }
}
