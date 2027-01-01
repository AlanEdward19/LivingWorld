using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

public class FamilyObservationTests
{
    [Fact]
    public void Scenario_switch_survives_a_save_and_the_daily_system_teaches_only_when_enabled()
    {
        var (world, clock) = ScenarioRunner.Create(44);
        Assert.DoesNotContain("LearnFromCaregivers", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        var rules = ScenarioWorldRules.ReadBrain(new() { ["LearnFromCaregivers"] = true });
        Assert.True(rules.IsSuccess, rules.Error);
        world.UseBrain(rules.Value);
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(restored.BrainRules!.LearnFromCaregivers);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        var other = new WorldClock(ScenarioRunner.DefaultSystems());
        clock.Run(world, 30 * world.Calendar.HoursPerDay);
        other.Run(restored, 30 * restored.Calendar.HoursPerDay);
        Assert.True(clock.Systems.OfType<SkillTeachingSystem>().Single().FamilyLessons > 0);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        var (off, normal) = ScenarioRunner.Create(44);
        normal.Run(off, 30 * off.Calendar.HoursPerDay);
        Assert.Equal(0, normal.Systems.OfType<SkillTeachingSystem>().Single().FamilyLessons);
    }

    private static (WorldState, SkillTeachingSystem, Household, Npc, Npc) Family()
    {
        var (world, clock) = ScenarioRunner.Create(42);
        var teaching = clock.Systems.OfType<SkillTeachingSystem>().Single();
        bool Young(Npc n) => n.AgeYears(world.CurrentDate) <= world.LifeStageRules.ChildMaxAge;
        var child = world.Npcs.First(n => n.IsAlive && Young(n) && n.Household is { } id
            && world.FindHousehold(id)!.Members.Any(m => world.FindNpc(m) is { IsAlive: true } a && !Young(a)));
        var home = world.FindHousehold(child.Household!.Value)!;
        var adult = home.Members.Select(world.FindNpc).First(n => n is { IsAlive: true } && !Young(n))!;
        return (world, teaching, home, child, adult);
    }

    [Fact]
    public void A_child_only_learns_once_while_awake_with_a_caregiver_at_home()
    {
        var (world, teaching, home, child, adult) = Family();
        child.SetBrain(BrainState.Neutral());
        adult.SetBrain(BrainState.Neutral());
        adult.Brain!.ActionMeans[(int)ActionType.Work] = 40;
        adult.SetCurrentAction(ActionType.Work, 0);
        child.MoveTo(home.Location, 0);
        adult.MoveTo(home.Location, 0);
        child.SetCurrentAction(ActionType.Sleep, 0);
        teaching.ObserveFamily(world, child);
        Assert.Equal(BrainState.Unknown, child.Brain!.ActionMeans[(int)ActionType.Work]);

        child.SetCurrentAction(ActionType.Idle, 0);
        adult.MoveTo(world.Npcs.First(n => n.CurrentLocation != home.Location).CurrentLocation, 0);
        teaching.ObserveFamily(world, child);
        Assert.Equal(BrainState.Unknown, child.Brain.ActionMeans[(int)ActionType.Work]);
        adult.MoveTo(home.Location, 0);
        teaching.ObserveFamily(world, child);
        Assert.Equal(40, child.Brain.ActionMeans[(int)ActionType.Work]);
        adult.Brain.ActionMeans[(int)ActionType.Work] = -40;
        teaching.ObserveFamily(world, child);
        Assert.Equal(40, child.Brain.ActionMeans[(int)ActionType.Work]);
    }

    [Fact]
    public void A_shared_expectation_can_be_disproved_by_personal_experience()
    {
        var (world, teaching, home, child, adult) = Family();
        child.MoveTo(home.Location, 0);
        child.SetCurrentAction(ActionType.Idle, 0);
        adult.MoveTo(home.Location, 0);
        adult.SetCurrentAction(ActionType.Work, 0);
        adult.SetBrain(BrainState.Neutral());
        child.SetBrain(BrainState.Neutral());
        adult.Brain!.ActionMeans[(int)ActionType.Work] = 80;
        adult.Brain.ActionMeans[(int)ActionType.Buy] = 16;
        Assert.Equal(1, teaching.ObserveFamily(world, child));
        Assert.Equal(80, child.Brain!.ActionMeans[(int)ActionType.Work]);
        Assert.Equal(BrainState.Unknown, child.Brain.ActionMeans[(int)ActionType.Buy]);
        Span<double> groups = stackalloc double[BrainState.Groups];
        groups.Clear();
        groups[1] = 1;
        BrainMechanic.Remember(child, ActionType.Work, groups);
        BrainMechanic.Learn(world, child, ActionType.Work, -80);
        Assert.True(child.Brain.GainOf(ActionType.Work, 1) < 0);
        Assert.Equal(0, teaching.ObserveFamily(world, child));
        Assert.True(child.Brain.ActionMeans[(int)ActionType.Work] < 80);
    }
}
