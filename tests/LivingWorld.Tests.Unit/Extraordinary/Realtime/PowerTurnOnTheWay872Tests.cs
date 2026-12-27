using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#872: quem corre por poder paga a energia do caminho inteiro, também do trecho andado antes de virar ou de largar a ida.</summary>
public class PowerTurnOnTheWay872Tests
{
    private const double PerSecond = 2;
    private static readonly string Runner = Power("corredor", $"\"movement.sprint:6:{PerSecond}\"", mode: "Passive", extra: "\"Energy\": { \"Max\": 10000, \"Start\": 1 }");

    private static int Steps(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>A pessoa sai correndo para o posto mais longe e está no meio do caminho; <c>Start</c> é o instante em que saiu e <c>Energy</c> a de então.</summary>
    private static (PowerArena A, long Start, double Energy) Midway()
    {
        var a = Of(3, Runner, "corredor", player: false);
        a.Fast(Fine);
        var post = a.World.Workplaces.OrderByDescending(w => Steps(w.Location, a.Hero.CurrentLocation)).ThenBy(w => w.Id.Value).First();
        a.Hero.Hire(post.Id);
        double energy = a.Energy;
        BehaviorDecisionSystem.GoToWorkNow(a.World, a.Ctx, a.Hero);
        long start = a.Hero.ActionStartedAtMs;
        Assert.Equal(ActionType.Travel, a.Hero.CurrentAction);
        a.Fast((int)((a.Hero.TravelLegEndMs - start) / 2));
        Assert.Equal((ActionType.Travel, StandReservation.EndOf(a.World, a.Hero, post.Location)), (a.Hero.CurrentAction!.Value, a.Hero.TravelLegTo!.Value)); // #772: até o posto guardado
        Assert.Equal(energy, a.Energy, 3); // no meio da ida ainda não pagou nada
        return (a, start, energy);
    }

    [Fact]
    public void Who_turns_midway_pays_both_legs()
    {
        var (a, start, energy) = Midway();
        var second = a.World.Workplaces.Where(w => w.Id != a.Hero.Employer).OrderByDescending(w => Steps(w.Location, PlayerGround.PoseOf(a.World, a.Hero))).ThenBy(w => w.Id.Value).First();
        a.Hero.Hire(second.Id);
        a.World.ReplaceNpcWakeAtMs(a.Hero.Id.Value, a.World.CurrentDate.TotalMilliseconds + Fine);
        a.Fast(Fine);
        Assert.Equal(StandReservation.EndOf(a.World, a.Hero, second.Location), a.Hero.TravelLegTo); // #772
        long turned = a.Hero.ActionStartedAtMs;
        Assert.True(turned > start);
        Assert.Equal(PerSecond * (turned - start) / 1000.0, energy - a.Energy, 1); // a primeira perna, na virada
        for (int i = 0; i < 20_000 && a.Hero.CurrentLocation != second.Location; i++) a.Fast(Fine);
        Assert.Equal(second.Location, a.Hero.CurrentLocation);
        double both = PerSecond * (a.World.CurrentDate.TotalMilliseconds - start) / 1000.0;
        Assert.InRange(energy - a.Energy, both - 1, both + 0.1); // e a segunda, na chegada (o motor a vê até 0,5 s depois)
    }

    /// <summary>#201: com uma pequena nos braços, o sequestro para o corpo antes de o levar; o caminho andado até ali é pago do mesmo jeito.</summary>
    [Fact]
    public void Who_is_kidnapped_with_a_child_in_the_arms_pays_the_road_so_far()
    {
        var (a, start, energy) = Midway();
        long now = a.World.CurrentDate.TotalMilliseconds;
        var child = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) < 12);
        child.MoveTo(a.Hero.CurrentLocation, a.World.CurrentDate.TotalHours);
        LivingWorld.Simulation.Population.Family.ChildCare.Lift(a.World, a.Hero, child, a.World.CurrentDate.TotalHours);
        a.World.UseCrime(CrimeRules.Default with { Kidnapping = new KidnappingRules() });
        Kidnapping.Abduct(a.World, a.Ctx, a.Other, a.Hero, "posse", 0, a.World.Rng.OneShot("k"));
        Assert.True(a.World.IsHeld(a.Hero.Id));
        Assert.Null(child.CarriedBy);
        Assert.Equal(PerSecond * (now - start) / 1000.0, energy - a.Energy, 3);
    }

    public enum Drop { AnotherAction, TheWheel, Grabbed, Jailed, Kidnapped }

    [Theory]
    [InlineData(Drop.AnotherAction)]
    [InlineData(Drop.TheWheel)]
    [InlineData(Drop.Grabbed)]
    [InlineData(Drop.Jailed)] // #1264
    [InlineData(Drop.Kidnapped)]
    public void Who_drops_the_trip_pays_the_road_so_far_once(Drop drop)
    {
        var (a, start, energy) = Midway();
        var here = PlayerGround.PoseOf(a.World, a.Hero);
        long now = a.World.CurrentDate.TotalMilliseconds;
        switch (drop)
        {
            case Drop.AnotherAction: Assert.True(BehaviorDecisionSystem.StopOnTheWay(a.World, a.Ctx, a.Hero, now)); break;
            case Drop.TheWheel: PlayerCommands.TakeTheWheel(a.World, a.Hero); break;
            case Drop.Jailed:
                a.World.UseCrime(CrimeRules.Default with { Court = new CourtRules() });
                CourtCustody.Put(a.World, a.Hero, CustodyKind.Awaiting, 0, here, null, a.World.CurrentDate.TotalHours);
                break;
            case Drop.Kidnapped:
                Seizure.Take(a.World, a.Hero, here, a.World.CurrentDate.TotalHours);
                break;
            default: PowerCombat.Grab(a.World, a.Ctx, a.Other, a.Hero, new PowerGrab(100_000, 4000)); break;
        }

        Assert.Equal((drop is Drop.Jailed or Drop.Kidnapped ? ActionType.Sleep : ActionType.Idle, here), (a.Hero.CurrentAction!.Value, a.Hero.CurrentLocation));
        double road = PerSecond * (now - start) / 1000.0;
        Assert.Equal(road, energy - a.Energy, 3);
        BehaviorDecisionSystem.StopOnTheWay(a.World, a.Ctx, a.Hero, now);
        PlayerCommands.TakeTheWheel(a.World, a.Hero);
        Assert.Equal(road, energy - a.Energy, 3); // uma vez só
    }

    [Fact]
    public void Who_is_teleported_midway_pays_the_road_so_far_once()
    {
        var (a, start, energy) = Midway();
        long now = a.World.CurrentDate.TotalMilliseconds;
        var free = Enumerable.Range(0, a.World.Map.Width).SelectMany(x => Enumerable.Range(0, a.World.Map.Height).Select(y => new CellCoord(x, y)))
            .First(c => TeleportMechanic.DestinationError(a.World, c) is null);
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, free);
        Assert.Equal((ActionType.Idle, free), (a.Hero.CurrentAction!.Value, a.Hero.CurrentLocation));
        double road = PerSecond * (now - start) / 1000.0;
        Assert.Equal(road, energy - a.Energy, 3);
        TeleportMechanic.Move(a.World, a.Ctx, a.Hero, free);
        Assert.Equal(road, energy - a.Energy, 3); // uma vez só
    }

    [Fact]
    public void Who_is_stopped_in_flight_pays_the_flight_once()
    {
        string wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10:5\"", costs: "\"energy.spend:7\"", extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }");
        var (a, roof, _) = PowerStopFlightTests.OverAHouse(street: true, wings);
        double energy = a.Energy;
        Assert.True(BehaviorDecisionSystem.StopOnTheWay(a.World, a.Ctx, a.Hero, a.World.CurrentDate.TotalMilliseconds));
        Assert.Equal(roof, a.Hero.CurrentLocation);
        Assert.NotNull(PowerMobility.AirOf(a.World, a.Hero)); // desce dali
        Assert.Equal(7, energy - a.Energy, 3);
    }
}
