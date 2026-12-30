using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: levar uma pessoa crescida nos braços custa força, velocidade e fôlego, e quem vai de carona não tem o poder que a protege.</summary>
public class LiftedPeople1361Tests
{
    private static PowerArena Arena(int mps, int strength = 3)
    {
        var a = Of(3, Power("corredor", $"\"movement.sprint:{mps}\", \"attribute.strength:{strength}\"", mode: "Passive"), "corredor",
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld });
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 1, start.Y));
        a.Fast(Fine);
        EmptyArms(a, a.Hero);
        EmptyArms(a, a.Other);
        return a;
    }

    /// <summary>Quem já leva o próprio filho não leva mais ninguém: a cena começa sem criança no colo.</summary>
    internal static void EmptyArms(PowerArena a, Npc npc)
    {
        foreach (long child in npc.Arms?.Children ?? []) a.World.FindNpc(new NpcId(child))?.SetCarriedBy(null);
        npc.SetArms(null);
    }

    private static Result<InteractionResult> Do(PowerArena a, string verb) => a.Service.Interact(a.World, "alan", "person", a.Other.Id.Value, verb);

    private static void Trusts(PowerArena a)
    {
        a.World.ImportRelationship(new RelationshipKey(a.Other.Id, a.Hero.Id), Relationship.FromAxes(60, 60, 0, 0, 0));
    }

    private static double Run(PowerArena a, int steps)
    {
        double top = 0;
        for (int i = 0; i < steps && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, true);
            a.Clock.Tick(a.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return top;
    }

    [Fact]
    public void Awake_nobody_is_carried_by_a_stranger_and_who_trusts_goes()
    {
        var a = Arena(60);
        Assert.False(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.Null(a.Hero.Arms);
        Trusts(a);
        var taken = Do(a, LiftedPeople.LiftVerb);
        Assert.True(taken.IsSuccess, taken.Error);
        Assert.Equal(a.Other.Id, LiftedPeople.Held(a.World, a.Hero)!.Id);
        Assert.True(Do(a, LiftedPeople.PutVerb).IsSuccess);
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
    }

    [Fact]
    public void Who_is_helpless_is_carried_without_being_asked()
    {
        var a = Arena(60);
        a.Other.SetHealth(10);
        var taken = Do(a, LiftedPeople.LiftVerb);
        Assert.True(taken.IsSuccess, taken.Error);
    }

    [Fact]
    public void Only_who_is_strong_enough_lifts()
    {
        var a = Arena(60);
        var heavy = a.World.Npcs.Where(n => n.IsAlive).MaxBy(n => n.Weight)!;
        var small = a.World.Npcs.Where(n => n.IsAlive && n.Arms is null && n.AgeYears(a.World.CurrentDate) is >= 6 and < 12).MinBy(n => n.MuscleMass)!;
        Assert.False(LiftedPeople.Offered(a.World, small, heavy));
        Assert.True(LiftedPeople.MostKg(a.World, a.Hero) > LiftedPeople.MostKg(a.World, small));
    }

    [Fact]
    public void The_weight_slows_him_tires_him_and_the_carried_one_goes_along()
    {
        var alone = Arena(60);
        PlayerControlTests.Place(alone.World, alone.Other, new CellCoord(1, 1)); // ninguém no meio da pista
        double free = Run(alone, 60);
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.InRange(LiftedPeople.Toil(a.World, a.Hero), 1.3, 3);
        double loaded = Run(a, 60);
        Assert.InRange(loaded, free * 0.5, free * 0.95);
        Assert.Equal(PlayerGround.PoseOf(a.World, a.Hero), PlayerGround.PoseOf(a.World, a.Other));
        Assert.Equal(100, a.Other.Health);
    }

    [Fact]
    public void Faster_than_a_body_stands_the_wind_hurts_only_the_one_without_the_power()
    {
        var a = Arena(300, strength: 10);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Hero.SetFine(PlayerWalk.FineOf(a.World, a.Hero, a.World.CurrentDate.TotalMilliseconds) with { HeadingX = 1000, Run = true, Cmps = 24000, AtMs = a.World.CurrentDate.TotalMilliseconds, CmdMs = a.World.CurrentDate.TotalMilliseconds });
        for (int i = 0; i < 21; i++)
        {
            LiftedPeople.Rode(a.World, a.Ctx, a.Hero, 240, Fine);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.InRange(a.Other.Health, 1, 90);
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void In_a_fall_both_are_hurt_and_he_drops_who_he_carries()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1000, 0, 30);
        a.Fast(8000);
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
        Assert.True(a.Other.Health < 100, $"{a.Other.Health}");
    }

    [Fact]
    public void Whoever_he_carries_survives_the_save()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.True(back.FindNpc(a.Hero.Id)!.Arms!.Lifted);
        Assert.Equal(a.Other.Id, LiftedPeople.Held(back, back.FindNpc(a.Hero.Id)!)!.Id);
    }
}
