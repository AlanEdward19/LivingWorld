using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1546. Experimento isolado: quem presencia uma atividade em casa pode aprender uma expectativa
/// inicial com os cuidadores presentes. O que já viveu ou aprendeu não é substituído por outra opinião.</summary>
public class FamilyObservationTests
{
    internal static int Observe(WorldState world)
    {
        int learned = 0;
        foreach (var child in world.Npcs)
        {
            if (!child.IsAlive || world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) != LifeStage.Child
                || child.CurrentAction == ActionType.Sleep || child.Household is not { } id
                || world.FindHousehold(id) is not { } home || child.CurrentLocation != home.Location) continue;
            learned += Listen(world, child, home.Members.Select(world.FindNpc));
        }

        return learned;
    }

    private static int Listen(WorldState world, Npc child, IEnumerable<Npc?> family)
    {
        Span<long> sums = stackalloc long[BrainState.Actions];
        Span<int> counts = stackalloc int[BrainState.Actions];
        sums.Clear();
        counts.Clear();
        foreach (var adult in family)
        {
            if (adult is not { IsAlive: true, Brain: { } source, CurrentAction: { } action }
                || adult.CurrentLocation != child.CurrentLocation || adult == child
                || world.LifeStageRules.LifeStageOf(adult.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            int a = (int)action;
            if (source.ActionMeans[a] == BrainState.Unknown) continue;
            sums[a] += source.ActionMeans[a];
            counts[a]++;
        }

        int learned = 0;
        for (int a = 0; a < counts.Length; a++)
        {
            if (counts[a] == 0 || child.Brain?.ActionMeans[a] is not (null or BrainState.Unknown)) continue;
            short estimate = (short)Math.Round((double)sums[a] / counts[a], MidpointRounding.AwayFromZero);
            if (estimate == BrainState.Unknown) continue;
            if (child.Brain is null) child.SetBrain(BrainState.Neutral());
            child.Brain!.ActionMeans[a] = estimate;
            learned++;
        }

        if (learned > 0) child.TouchBrain();
        return learned;
    }

    [Fact]
    public void A_shared_expectation_can_be_disproved_by_personal_experience()
    {
        var (world, _) = ScenarioRunner.Create(42);
        var adult = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) > world.LifeStageRules.ChildMaxAge);
        var child = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) <= world.LifeStageRules.ChildMaxAge);
        adult.MoveTo(child.CurrentLocation, 0);
        adult.SetCurrentAction(ActionType.Work, 0);
        adult.SetBrain(BrainState.Neutral());
        child.SetBrain(BrainState.Neutral());
        adult.Brain!.ActionMeans[(int)ActionType.Work] = 80;
        adult.Brain.ActionMeans[(int)ActionType.Buy] = 16;
        Assert.Equal(1, Listen(world, child, [adult]));
        Assert.Equal(80, child.Brain!.ActionMeans[(int)ActionType.Work]);
        Assert.Equal(BrainState.Unknown, child.Brain.ActionMeans[(int)ActionType.Buy]);
        Span<double> groups = stackalloc double[BrainState.Groups];
        groups.Clear();
        groups[1] = 1;
        BrainMechanic.Remember(child, ActionType.Work, groups);
        BrainMechanic.Learn(world, child, ActionType.Work, -80);
        Assert.True(child.Brain.GainOf(ActionType.Work, 1) < 0);
        Assert.Equal(0, Listen(world, child, [adult]));
        Assert.True(child.Brain.ActionMeans[(int)ActionType.Work] < 80);
    }
}
