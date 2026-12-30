using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem sofreu na mão de um velocista e sabe quem ele é arma o chão contra ele; só a velocidade cai na armadilha.</summary>
public class Snares1361Tests
{
    private static PowerArena Arena()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor",
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld });
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 20, start.Y + 8));
        return a;
    }

    private static void Set(PowerArena a, int ahead, double? grip = null) =>
        a.World.SetSnares([new Snare(a.Hero.CurrentLocation.X + ahead, a.Hero.CurrentLocation.Y, a.Other.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 48, grip)]);

    private static void Go(PowerArena a, int steps, bool run)
    {
        a.Fast(Fine);
        for (int i = 0; i < steps && a.Hero.IsAlive && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, run, 0, run ? 100 : 0);
            a.Clock.Tick(a.World, Fine);
        }
    }

    [Fact]
    public void The_rope_drops_who_runs_and_whoever_set_it_answers_for_the_fall()
    {
        var a = Arena();
        Set(a, 24);
        Go(a, 80, run: true);
        Assert.Equal(HighSpeed.Snared, a.Hero.Combat?.Thrown?.Cause);
        Assert.Equal(a.Other.Id.Value, a.Hero.Combat!.Thrown!.By);
        Assert.Null(a.World.Snares);
    }

    [Fact]
    public void Who_walks_steps_over_it()
    {
        var a = Arena();
        Set(a, 3);
        Go(a, 160, run: false);
        Assert.False(Impacts.Down(a.World, a.Hero));
        Assert.NotNull(a.World.Snares);
    }

    [Fact]
    public void Grease_takes_the_grip_of_the_ground()
    {
        var a = Arena();
        double before = HighSpeed.Grip(a.World, a.Hero);
        Set(a, 0, 0.2);
        Assert.Equal(Math.Min(before, 0.2), HighSpeed.Grip(a.World, a.Hero));
    }

    [Fact]
    public void Only_who_knows_him_and_was_hurt_by_him_plans_against_him()
    {
        var a = Arena();
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
        Assert.Null(Evening(a).World.Snares);
        long tick = a.World.CurrentDate.TotalHours;
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, tick, 0.5, new LifeEventImpact(60, Fear: 0.2), a.Other.CurrentLocation);
        Assert.Null(Evening(a).World.Snares);
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.Violence, a.Hero.Id.Value, tick, 0.9, new LifeEventImpact(80, Anger: 0.6));
        var set = Assert.Single(Evening(a).World.Snares!.Snares);
        Assert.Equal((a.Other.Id.Value, a.Hero.Id.Value), (set.By, set.Against));
        Assert.Equal(set, Assert.Single(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)).Snares!.Snares));
    }

    [Fact]
    public void Who_trusts_the_one_who_armed_closes_another_side_and_a_stranger_does_not()
    {
        foreach (bool trusts in (bool[])[true, false])
        {
            var a = Arena();
            var at = a.Other.CurrentLocation;
            var friend = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Other.Id && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.City == a.Hero.City
                && n.Household != a.Other.Household && n.Household != a.Hero.Household);
            a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
            PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, a.World.CurrentDate.TotalHours, 0.5, new LifeEventImpact(60, Fear: 0.2), at);
            a.World.SetSnares([new Snare(at.X, at.Y, friend.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 72, null)]);
            a.World.ImportRelationship(new RelationshipKey(a.Other.Id, friend.Id), trusts ? Relationship.FromAxes(60, 60, 0, 0, 0) : Relationship.FromAxes(0, 0, 0, 0, 0));
            var mine = Evening(a).World.Snares!.Snares.Where(s => s.By == a.Other.Id.Value).ToList();
            if (!trusts) Assert.Empty(mine);
            else Assert.Equal(4, Math.Max(Math.Abs(Assert.Single(mine).X - at.X), Math.Abs(mine[0].Y - at.Y)));
        }
    }

    /// <summary>A hora de armar chega com ele acordado onde está.</summary>
    private static PowerArena Evening(PowerArena a)
    {
        var at = a.Other.CurrentLocation;
        do a.Clock.Tick(a.World, WorldMillis.PerHour);
        while (a.World.CurrentDate.TotalHours % a.World.Calendar.HoursPerDay != 20);
        PlayerControlTests.Place(a.World, a.Other, at);
        a.Other.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalHours);
        HighSpeed.ArmSnares(a.World, new LivingWorld.Simulation.Scheduling.TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink));
        return a;
    }
}
