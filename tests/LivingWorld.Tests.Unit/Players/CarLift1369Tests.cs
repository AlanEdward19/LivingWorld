using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Catalog;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1369: erguer, levar e arremessar um carro parado: só quem tem força para o peso dele, e quem está onde ele cai se machuca.</summary>
public sealed class CarLift1369Tests
{
    private const string Body = "corpo-de-outro-sol";

    /// <summary>A vila com carros, e o corpo de outro sol (ou não) junto de um deles.</summary>
    private static (GiftVillage V, long Home, CellCoord Car) Beside(bool strong = true)
    {
        var period = JsonNode.Parse(PackFixtures.Read("periods", "sandbox-casal.json"))!.AsObject();
        (period["Players"] as JsonObject ?? (JsonObject)(period["Players"] = new JsonObject()))["Impact"] = new JsonObject(); // como os mundos de herói
        var v = new GiftVillage(20, period);
        Assert.True(v.Service.Incarnate(v.World, v.Hero.Id, "p", PossessionMode.Full).IsSuccess);
        if (strong) Assert.True(v.Give(Body).IsSuccess);
        v.Clock.Tick(v.World, 50);
        var car = DailyCar.InCity(v.World, v.Hero.City).First(c => c.Trip is null && Side(v.World, c.Cell) is not null);
        Place(v.World, v.Hero, Side(v.World, car.Cell)!.Value);
        return (v, car.Home, car.Cell);
    }

    private static CellCoord? Side(WorldState world, CellCoord car)
    {
        foreach (var (dx, dy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2) })
            if (new CellCoord(car.X + dx, car.Y + dy) is var cell && PlayerGround.Walkable(world, cell) && PlayerGround.At(world, cell) is null) return cell;
        return null;
    }

    private static InteractionOffer? Offer(GiftVillage v) => PlayerInteractions.Offers(v.World, v.Hero).SingleOrDefault(o => o.Kind == CarLift.Kind);

    private static void Do(GiftVillage v, long home, string verb, int? degrees = null)
    {
        var done = PlayerInteractions.Interact(v.World, v.Context, v.Hero, CarLift.Kind, home, verb, degrees);
        Assert.True(done.IsSuccess, done.Error);
    }

    private static CellCoord CarAt(GiftVillage v, long home) => DailyCar.InCity(v.World, v.Hero.City).Single(c => c.Home == home).Cell;

    [Fact]
    public void Whoever_loses_the_power_with_the_car_up_drops_it()
    {
        var (v, home, _) = Beside();
        Do(v, home, CarLift.LiftVerb);
        v.World.RemoveExtraordinaryCarrier(v.Hero.Id);
        CarLift.Beat(v.World, v.Context, $"{CarLift.BeatEvent}|{v.Hero.Id.Value}");
        Assert.Null(CarLift.HolderOf(v.World, v.World.FindBuilding(new(home))!));
    }

    [Fact]
    public void Common_muscle_does_not_lift_a_car()
    {
        var (v, home, _) = Beside(strong: false);
        Assert.Null(Offer(v));
        Assert.False(PlayerInteractions.Interact(v.World, v.Context, v.Hero, CarLift.Kind, home, CarLift.LiftVerb).IsSuccess);
        Assert.True(CarLift.MostKg(v.World, v.Hero) < CarLift.CarKg(v.World));
    }

    [Fact]
    public void The_car_goes_with_whoever_lifts_it_slows_them_and_stays_where_it_is_put()
    {
        var (v, home, car) = Beside();
        Do(v, home, CarLift.LiftVerb);
        Assert.Equal([CarLift.ThrowVerb, CarLift.PutVerb], Offer(v)!.Verbs);
        Assert.InRange(CarLift.Share(v.World, v.Hero), 0.5, 0.99);
        Assert.False(ParkedCars.Of(v.World, v.Hero).At(car));
        Assert.False(DailyCar.ByBay(v.World, v.World.FindBuilding(new(home))!)); // #1418: a casa não sai nele
        Assert.False(CarWalk.AnyStray(v.World)); // nem há quem dê a volta num carro que não está no chão
        Assert.NotNull(DailyCar.Out(v.World, v.World.FindBuilding(new(home))!));

        var back = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(v.World, out _));
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(home, CarLift.HomeOfHeld(back, back.FindNpc(v.Hero.Id)!)!.Id.Value);

        var there = v.World.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().First(c => c != car && PlayerGround.At(v.World, c) is null);
        Place(v.World, v.Hero, there);
        Assert.Equal(there, CarAt(v, home));
        Do(v, home, CarLift.PutVerb);
        Assert.Equal(there, CarAt(v, home));
        Assert.Null(CarLift.HomeOfHeld(v.World, v.Hero));
    }

    /// <summary>#1426: quem pergunta pelos carros largados no mesmo instante vê o que foi pousado e não vê o que está nas mãos.</summary>
    [Fact]
    public void Lifting_and_putting_down_a_car_changes_the_cars_left_around_at_once()
    {
        var (v, home, car) = Beside();
        Assert.False(Left());
        Do(v, home, CarLift.LiftVerb);
        Place(v.World, v.Hero, v.World.Buildings.Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>().First(c => c != car && PlayerGround.At(v.World, c) is null));
        Assert.False(Left());
        Do(v, home, CarLift.PutVerb);
        Assert.True(Left());
        Do(v, home, CarLift.LiftVerb);
        Assert.False(Left());

        bool Left() => CarWalk.StraysOf(v.World, CarBays.Of(v.World)!).Cars.Any(c => c.Home.Id.Value == home);
    }

    [Fact]
    public void A_thrown_car_lands_ahead_and_hurts_whoever_is_there()
    {
        var (v, home, _) = Beside();
        Do(v, home, CarLift.LiftVerb);
        var from = PlayerGround.PoseOf(v.World, v.Hero);
        int way = new[] { 0, 90, 180, 270 }.First(d => Enumerable.Range(1, 8).All(i => Ahead(from, d, i) is var c && v.World.Map.TryGetCell(c, out _) && PlayerGround.At(v.World, c) is null));
        // onde cai: a conta de quem arremessa, sem ninguém no caminho
        double mps = CarLift.ThrowMps(CarLift.MostKg(v.World, v.Hero), CarLift.CarKg(v.World)!.Value);
        Assert.InRange(mps, 4, 30);
        var victim = v.World.AliveNpcIndex.Alive.First(n => n.Id != v.Hero.Id && n.City == v.Hero.City && n.AgeYears(v.World.CurrentDate) >= 18 && Impacts.CanBeMoved(v.World, n));
        Do(v, home, CarLift.ThrowVerb, way);
        var fell = CarAt(v, home);
        Assert.InRange(Math.Abs(fell.X - from.X) + Math.Abs(fell.Y - from.Y), 2, 40);
        Assert.Null(CarLift.HomeOfHeld(v.World, v.Hero));

        Place(v.World, v.Hero, new CellCoord(fell.X, fell.Y));
        Do(v, home, CarLift.LiftVerb);
        Place(v.World, v.Hero, from);
        Place(v.World, victim, fell);
        double before = victim.Health;
        Do(v, home, CarLift.ThrowVerb, way);
        Assert.Equal(fell, CarAt(v, home));
        for (int i = 0; i < 100; i++) v.Clock.Tick(v.World, 50);
        Assert.True(!victim.IsAlive || victim.Health < before, "o carro caiu em cima e não feriu");
    }

    private static CellCoord Ahead(CellCoord from, int degrees, int cells) => degrees switch
    {
        0 => new(from.X, from.Y - cells),
        90 => new(from.X + cells, from.Y),
        180 => new(from.X, from.Y + cells),
        _ => new(from.X - cells, from.Y),
    };
}
