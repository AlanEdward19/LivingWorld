using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Mining;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem vai aonde há um carro parado chega ao lado dele, ninguém atravessa a rua num salto, e carro nenhum tranca uma porta ou um pedaço de rua.</summary>
public class ParkedCarsWay1361Tests
{
    private static void Put(WorldState world, Npc npc, CellCoord cell)
    {
        npc.ExitBuilding();
        npc.SetBodyTask(null);
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetFine(null);
    }

    private static bool Free(WorldState world, ParkedCars lot, CellCoord cell) => PlayerGround.Walkable(world, cell) && PlayerGround.At(world, cell) is null && !lot.At(cell);

    private static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>Os carros na vaga e, para cada um, uma célula livre de 5 a 11 dali na mesma linha.</summary>
    private static List<(CellCoord Car, CellCoord Start)> Trips(WorldState world, Npc npc)
    {
        var lot = ParkedCars.Of(world, npc);
        var trips = new List<(CellCoord, CellCoord)>();
        foreach (var car in DailyCar.InCity(world, npc.City))
        {
            if (car.Trip is not null || !lot.At(car.Cell)) continue;
            for (int k = 0; k < 28; k++)
            {
                int d = 5 + k / 4;
                var start = new CellCoord(car.Cell.X + (k % 4 == 0 ? d : k % 4 == 1 ? -d : 0), car.Cell.Y + (k % 4 == 2 ? d : k % 4 == 3 ? -d : 0));
                if (!Free(world, lot, start) || PlayerWalk.Route(world, npc, 0, start, car.Cell, c => PlayerGround.At(world, c), null) is null) continue; // nem sem carro se chegava
                trips.Add((car.Cell, start));
                break;
            }
        }
        Assert.True(trips.Count >= 3, $"{trips.Count} carros");
        return trips;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Going_to_a_parked_car_or_to_who_is_in_its_place_ends_beside_it(bool person)
    {
        var game = Couple(body: true, 7, 275);
        var (world, marina, rafael) = (game.World, game.Marina, game.Rafael);
        game.Host.SetAccelerated(false);
        game.Host.SetManualDelta(100);
        foreach (var (car, start) in Trips(world, marina))
        {
            game.Host.Cycle(game.Service);
            Put(world, marina, start);
            Put(world, rafael, person ? car : new CellCoord(start.X, start.Y));
            var order = game.Service.Go(world, "alan", person ? null : car.X, person ? null : car.Y, person ? rafael.Id.Value : null, null, null);
            Assert.True(order.IsSuccess, order.Error);
            for (int i = 0; i < 300 && marina.BodyTask is { Action: PlayerGo.Action }; i++)
            {
                game.Host.Cycle(game.Service);
                if (person && PlayerGround.PoseOf(world, rafael) != car) Put(world, rafael, car); // ele não sai dali
            }
            var end = PlayerGround.PoseOf(world, marina);
            var lot = ParkedCars.Of(world, marina);
            Assert.False(lot.At(end), $"parou dentro do carro em {car}");
            Assert.True(Far(end, car) <= 2, $"de {start} ao carro em {car}, parou em {end}");
        }
    }

    /// <summary>Quem vai sozinho (à visita, buscar um móvel) anda célula a célula até o lado do carro que está no destino; sem caminho nenhum, não sai do lugar.</summary>
    [Fact]
    public void An_errand_never_jumps_to_its_end()
    {
        var game = Couple(body: false, 7, 275);
        var (world, marina) = (game.World, game.Marina);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        foreach (var (car, start) in Trips(world, marina))
        {
            Put(world, marina, start);
            long now = world.CurrentDate.TotalMilliseconds;
            bool arrived = false;
            for (int i = 0; i < 60 && !arrived; i++)
            {
                var before = marina.CurrentLocation;
                arrived = HighSpeed.Hop(world, ctx, marina, car, now, 1000).Arrived;
                Assert.True(Far(before, marina.CurrentLocation) <= 1, $"saltou de {before} a {marina.CurrentLocation}");
            }
            Assert.True(arrived);
            Assert.InRange(Far(marina.CurrentLocation, car), 1, 2);
        }
        var here = marina.CurrentLocation;
        var gone = HighSpeed.Hop(world, ctx, marina, new CellCoord(-5, -5), world.CurrentDate.TotalMilliseconds, 1000); // fora do mapa
        Assert.True(gone is { Lost: true, Arrived: false });
        Assert.Equal(here, marina.CurrentLocation);
    }

    private static int Reach(WorldState world, Func<CellCoord, bool> barred, CellCoord from, int enough)
    {
        var seen = new HashSet<CellCoord> { from };
        var queue = new Queue<CellCoord>([from]);
        while (queue.Count > 0 && seen.Count < enough)
        {
            var cell = queue.Dequeue();
            for (int k = 0; k < 9; k++)
            {
                var next = new CellCoord(cell.X + k % 3 - 1, cell.Y + k / 3 - 1);
                if (seen.Contains(next) || PlayerGround.At(world, next) is not null || PlayerGround.GroundRefusal(world, 0, null, cell, next, c => PlayerGround.At(world, c)) is not null || barred(next)) continue;
                seen.Add(next);
                queue.Enqueue(next);
            }
        }
        return seen.Count;
    }

    /// <summary>O carro largado em qualquer lugar perto de uma porta não a tranca, e segue sólido onde não tranca nada.</summary>
    [Fact]
    public void A_car_left_near_a_door_does_not_lock_it()
    {
        var game = Couple(body: false, 7, 275);
        var (world, marina) = (game.World, game.Marina);
        var home = world.FindBuilding(new BuildingId(DailyCar.InCity(world, marina.City).First(c => c.Trip is null).Home))!;
        home.Edit ??= new HomeEdit();
        int solid = 0, tried = 0;
        var locked = new List<string>();
        foreach (var building in world.Buildings.ToList())
        {
            if (building.CompletedAtTick > world.CurrentDate.TotalHours || PlayerGround.DoorOf(building) is not { } door || Reach(world, _ => false, door.Doorstep, 200) < 200) continue;
            for (int k = 0; k < 98; k++) // atravessado e ao comprido: quem o larga pode deixá-lo dos dois jeitos
            {
                var at = new CellCoord(door.Doorstep.X + k % 7 - 3, door.Doorstep.Y + k / 7 % 7 - 3);
                home.Edit.Car = null;
                if (at == door.Doorstep || !Free(world, ParkedCars.Of(world, marina), at)) continue;
                home.Edit.Car = new CarSpot(at.X, at.Y, k >= 49);
                var lot = ParkedCars.Of(world, marina, many: true);
                tried++;
                if (lot.At(at)) solid++;
                if (Reach(world, lot.At, door.Doorstep, 200) < 200) locked.Add($"porta {door.Doorstep}, carro {at}");
            }
        }
        Assert.Empty(locked);
        Assert.True(solid * 10 >= tried * 8, $"{solid} de {tried} são sólidos");
    }

    /// <summary>O carro largado na boca de um vão entre dois prédios, onde nenhuma vaga fica (#1418), não o fecha: não barra ninguém ali.</summary>
    [Fact]
    public void A_car_left_in_the_mouth_of_a_gap_does_not_shut_it()
    {
        var (world, _) = PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", "bairro-das-horas.json"), root => root.Remove(LivingWorld.Simulation.Packs.PeriodPacks.Key)));
        var npc = world.Npcs.First(n => n.IsAlive);
        var home = world.FindBuilding(new BuildingId(DailyCar.InCity(world, npc.City).First(c => c.Trip is null).Home))!;
        home.Edit ??= new HomeEdit();
        int open = 0, solid = 0;
        foreach (var at in world.Buildings.Select(PlayerGround.DoorOf).OfType<(CellCoord Door, CellCoord Doorstep)>().SelectMany(d => Enumerable.Range(0, 162).Select(k => (Cell: new CellCoord(d.Doorstep.X + k % 9 - 4, d.Doorstep.Y + k / 9 % 9 - 4), Along: k >= 81))).Distinct())
        {
            home.Edit.Car = null;
            if (!Free(world, ParkedCars.Of(world, npc), at.Cell)) continue;
            home.Edit.Car = new CarSpot(at.Cell.X, at.Cell.Y, at.Along);
            if (ParkedCars.Of(world, npc, many: true).At(at.Cell)) solid++;
            else open++;
        }
        Assert.True(open > 0 && solid > open * 5, $"{solid} são sólidos e {open} não");
    }

    /// <summary>Com todas as vagas cheias não sobra pedaço de rua fechado por carros.</summary>
    [Theory]
    [InlineData("bairro-das-horas", null)]
    [InlineData("vale-da-brasa", 2)]
    [InlineData("campina-do-poente", null)]
    public void No_car_closes_a_piece_of_street(string id, int? seed)
    {
        var (world, clock) = PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", $"{id}.json"), root =>
        {
            root.Remove(LivingWorld.Simulation.Packs.PeriodPacks.Key);
            if (seed is { } s) root["Seed"] = s;
        }));
        clock.Run(world, 2);
        var npc = world.Npcs.First(n => n.IsAlive);
        var lot = ParkedCars.Of(world, npc);
        var near = new HashSet<CellCoord>();
        foreach (var building in world.Buildings)
            foreach (var cell in HomeFreight.ParkCells(world, building) ?? [])
                for (int k = 0; k < 9; k++) near.Add(new CellCoord(cell.X + k % 3 - 1, cell.Y + k / 3 - 1));
        Assert.True(near.Count > 100);
        var shut = near.Where(c => PlayerGround.Walkable(world, c) && PlayerGround.At(world, c) is null && !lot.Full(c) && Reach(world, lot.Full, c, 300) < 300 && Reach(world, _ => false, c, 300) >= 300).ToList();
        Assert.Empty(shut);
        Assert.True(near.Count(lot.Full) >= 50); // e os carros seguem sólidos
    }

    /// <summary>Quem anda passo a passo (a acudir, a buscar alguém) dá a volta no carro em vez de desistir.</summary>
    [Fact]
    public void Who_goes_step_by_step_walks_around_the_car()
    {
        var game = Couple(body: false, 7, 275);
        var (world, marina) = (game.World, game.Marina);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        int pairs = 0;
        var failed = new List<string>();
        foreach (var (car, _) in Trips(world, marina))
            for (int k = 0; k < 24; k++)
            {
                double turn = k * Math.PI / 12;
                CellCoord At(double d, double t) => new(car.X + (int)Math.Round(Math.Cos(t) * d), car.Y + (int)Math.Round(Math.Sin(t) * d));
                var (from, to) = (At(6, turn), At(3, turn + Math.PI));
                var lot = ParkedCars.Of(world, marina);
                if (!Free(world, lot, from) || !Free(world, lot, to) || PlayerWalk.Route(world, marina, 0, from, to, c => PlayerGround.At(world, c)) is not { } route) continue;
                pairs++;
                Put(world, marina, from);
                for (int i = 0; i < 2 * route.Count + 10 && marina.CurrentLocation != to; i++) if (!PassageWitnesses.StepToward(world, ctx, marina, to)) break;
                if (marina.CurrentLocation != to) failed.Add($"{from} a {to}: parou em {marina.CurrentLocation}");
            }
        Assert.True(pairs >= 20, $"{pairs} pares");
        Assert.Empty(failed);
    }

    /// <summary>A mina abre e o monte cresce sem mudar prédio nenhum: se com eles o carro passa a ser a única saída de alguém, já não a fecha.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_check_follows_the_mine(bool heap)
    {
        var game = Couple(body: false, 7, 275);
        var (world, marina) = (game.World, game.Marina);
        var lot = ParkedCars.Of(world, marina);
        var (home, car, _, _, _) = DailyCar.InCity(world, marina.City).First(c => c.Trip is null && ParkedCars.Of(world, marina).At(c.Cell));
        var owner = world.FindBuilding(new BuildingId(home))!;
        (owner.Edit ??= new HomeEdit()).Car = CarBays.SpotAt(world, owner, car); // largado ali: não sai dali como a vaga, que foge do poço (#1418)
        world.CarsStray = null;
        lot = ParkedCars.Of(world, marina);
        Assert.True(lot.At(car));
        var side = car;
        while (lot.At(side)) side = new(side.X, side.Y + 1);
        if (!Free(world, lot, side)) for (side = car; lot.At(side);) side = new(side.X, side.Y - 1);
        Assert.True(Free(world, lot, side) && Reach(world, lot.At, side, 300) >= 300);
        var ledger = world.MineBook();
        var cuts = new List<MineCut>();
        for (int k = 0; k < 9; k++)
        {
            var cell = new CellCoord(side.X + k % 3 - 1, side.Y + k / 3 - 1);
            if (cell == side || !Free(world, lot, cell)) continue;
            cuts.Add(heap ? new MineCut { X = -100 - k, Y = -100, Shaft = true, SpoilX = cell.X, SpoilY = cell.Y, SpoilCells = 1 } : new MineCut { X = cell.X, Y = cell.Y, Shaft = true });
            ledger.Add(ledger.Open(1), cuts[^1]);
        }
        if (heap)
        {
            Assert.True(ParkedCars.Of(world, marina).At(car)); // ainda sem monte nenhum
            foreach (var cut in cuts) cut.SpoilLitres = 1;
        }
        Assert.Equal(car, HomeFreight.CarCell(world, owner)); // o carro não saiu do lugar: deixou de barrar
        Assert.True(Reach(world, ParkedCars.Of(world, marina).At, side, 300) >= 300, $"preso em {side}");
    }
}
