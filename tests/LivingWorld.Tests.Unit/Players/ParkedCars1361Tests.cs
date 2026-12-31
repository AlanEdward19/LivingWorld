using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: o carro parado é sólido para quem anda e para quem corre; quem já está dentro da pegada sai, ninguém fica preso em casa, e quem está no carro não é barrado por ele.</summary>
public class ParkedCars1361Tests
{
    private static (Run Run, (long Home, CellCoord Cell, int HeadX, int HeadY, CarTrip? Trip) Car, CellCoord Side, (int X, int Y) Way) Beside(ulong seed = 275)
    {
        var run = Couple(body: true, 7, seed);
        var world = run.World;
        foreach (var car in DailyCar.InCity(world, world.Cities.First().Id))
        {
            if (car.Trip is not null) continue;
            foreach (var way in new[] { (X: 1, Y: 0), (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1) })
            {
                var side = car.Cell;
                var lot = ParkedCars.Of(world, run.Marina);
                Assert.True(lot.At(car.Cell), $"o carro da casa {car.Home} ocupa {car.Cell}");
                while (lot.At(side)) side = new(side.X - way.X, side.Y - way.Y);
                var far = new CellCoord(side.X - way.X, side.Y - way.Y);
                if (Free(world, side) && Free(world, far) && PlayerGround.TerrainRefusal(world, 0, null, far, side, c => PlayerGround.At(world, c)) is null) return (run, car, side, way);
            }
        }
        throw new InvalidOperationException("nenhum carro com rua ao lado");
    }

    private static bool Free(WorldState world, CellCoord cell) => PlayerGround.Walkable(world, cell) && PlayerGround.At(world, cell) is null;

    private static void Put(WorldState world, Npc npc, CellCoord cell)
    {
        npc.ExitBuilding();
        npc.SetBodyTask(null);
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetFine(null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nobody_walks_or_runs_through_a_parked_car(bool run)
    {
        var (game, car, side, way) = Beside();
        var (world, marina) = (game.World, game.Marina);
        Put(world, marina, side);
        game.Host.SetAccelerated(false);
        game.Host.SetManualDelta(100);
        for (int i = 0; i < 40; i++)
        {
            game.Service.Walk(world, "alan", way.X * 1000, way.Y * 1000, run: run);
            game.Host.Cycle(game.Service);
            Assert.False(ParkedCars.Of(world, marina).At(PlayerGround.PoseOf(world, marina)), $"entrou no carro da casa {car.Home}, parado em {car.Cell}");
        }
        Assert.Equal(side, PlayerGround.PoseOf(world, marina)); // chegou a ele e parou
    }

    /// <summary>A máscara que o cliente usa para prever o passo diz o mesmo, e a rota dá a volta.</summary>
    [Fact]
    public void The_client_predicts_it_and_the_way_goes_around()
    {
        var (game, car, side, way) = Beside();
        var (world, marina) = (game.World, game.Marina);
        Put(world, marina, side);
        var into = new CellCoord(side.X + way.X, side.Y + way.Y);
        int bit = 1 << ((way.Y + 1) * 3 + way.X + 1);
        Assert.Equal(0, PlayerGround.Mask(world, 0, null, side, 0, marina)[0] & bit);
        Assert.Equal("move: há um carro parado ali", PlayerGround.StepRefusal(world, marina, side, into));
        var lot = ParkedCars.Of(world, marina);
        var past = into;
        while (lot.At(past) || !Free(world, past)) past = new(past.X + way.X, past.Y + way.Y);
        var route = PlayerWalk.Route(world, marina, 0, side, past, c => PlayerGround.At(world, c));
        Assert.NotNull(route);
        Assert.DoesNotContain(route, lot.At);
    }

    /// <summary>O carro parou em cima de alguém, ou o mundo foi salvo assim: a pessoa sai para qualquer lado.</summary>
    [Fact]
    public void Whoever_is_inside_the_car_area_gets_out()
    {
        var (game, car, side, way) = Beside();
        var (world, marina) = (game.World, game.Marina);
        Put(world, marina, car.Cell);
        game.Host.SetAccelerated(false);
        game.Host.SetManualDelta(100);
        for (int i = 0; i < 80 && ParkedCars.Of(world, marina).At(PlayerGround.PoseOf(world, marina)); i++)
        {
            game.Service.Walk(world, "alan", -way.X * 1000, -way.Y * 1000, run: false);
            game.Host.Cycle(game.Service);
        }
        Assert.False(ParkedCars.Of(world, marina).At(PlayerGround.PoseOf(world, marina)));
    }

    /// <summary>De toda porta se chega a todo canto: nenhum carro fecha a saída de uma casa.</summary>
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void No_car_locks_a_door(ulong seed)
    {
        var (game, _, side, _) = Beside(seed);
        var (world, marina) = (game.World, game.Marina);
        var lot = ParkedCars.Of(world, marina);
        int doors = 0;
        foreach (var building in world.Buildings)
        {
            if (building.CompletedAtTick > world.CurrentDate.TotalHours || PlayerGround.DoorOf(building) is not { } door) continue;
            Assert.False(lot.At(door.Doorstep));
            if (PlayerWalk.Route(world, marina, 0, door.Doorstep, side, c => PlayerGround.At(world, c), null) is null) continue; // já não se chegava sem carro nenhum
            Assert.NotNull(PlayerWalk.Route(world, marina, 0, door.Doorstep, side, c => PlayerGround.At(world, c), null, cars: lot));
            doors++;
        }
        Assert.True(doors >= 4);
    }

    /// <summary>O carro fora da vaga ocupa o lugar em que está, e a vaga fica livre; quem está ao volante não é barrado por carro nenhum.</summary>
    [Fact]
    public void The_car_is_solid_where_it_is_and_not_for_who_is_in_it()
    {
        var (game, car, side, way) = Beside();
        var (world, marina) = (game.World, game.Marina);
        var home = world.FindBuilding(new BuildingId(car.Home))!;
        var away = side;
        do away = new(away.X - way.X * 4, away.Y - way.Y * 4); while (!Free(world, away));
        (home.Edit ??= new HomeEdit()).Car = new CarSpot(away.X, away.Y);
        var lot = ParkedCars.Of(world, marina);
        Assert.True(lot.At(away));
        Assert.False(lot.At(car.Cell));
        home.Edit.Car = null;
        marina.SetBodyTask(new BodyTask(HomeFreight.DriveAction, 0, long.MaxValue) { Building = car.Home });
        Assert.False(ParkedCars.Of(world, marina).At(car.Cell));
    }

    /// <summary>Lançado contra o carro, o corpo bate e para nele, como na parede.</summary>
    [Fact]
    public void A_thrown_body_stops_at_the_car()
    {
        var (game, car, side, way) = Beside();
        var (world, marina) = (game.World, game.Marina);
        Put(world, marina, side);
        var course = PowerMobility.Course(world, marina, (side.X + 0.5, side.Y + 0.5), 0, way.X, way.Y, 60, ThrownHow.Fall, 70, new BodyImpactRules(), world.CurrentDate.TotalMilliseconds, null);
        Assert.False(ParkedCars.Of(world, marina).At(course.End));
        Assert.Contains(course.Shocks, s => s.Mps > 30);
    }

    [Fact]
    public void Without_the_car_in_the_data_nothing_bars_the_way()
    {
        var run = Couple(body: true, 7, 275, root => SandboxFixtures.WithoutDailyCar(root));
        foreach (var building in run.World.Buildings)
            if (HomeFreight.FrontOf(run.World, building) is { } front) Assert.False(ParkedCars.Of(run.World, run.Marina).At(front.Park));
    }
}
