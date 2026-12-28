using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#1255: funcionar é uma pergunta, dar trabalho é outra. A ideia que serve é tentada mesmo que demore; o esforço só escolhe entre as que servem.</summary>
public class SlowBuildTests
{
    private static readonly InventionRules Rules = InventionRules.Default;
    private static readonly InventionMind Mind = new(1, 900, 0, 0, 0, FailureMode.None, null, 0) { NeedMl = 5_000 };

    [Fact]
    public void A_slow_build_still_counts_as_working_and_loses_only_to_a_quicker_one_that_works()
    {
        var quick = new LivingWorld.Domain.Invention.Performance(FailureMode.None, 1, 80_000, 1, 1, 500, 600);
        var slow = quick with { BuildMinutes = 2_000_000 };
        Assert.True(InventionSystem.Serves(InventionSystem.Score(slow)));
        Assert.True(InventionSystem.Score(quick) > InventionSystem.Score(slow));
        foreach (var failure in Enum.GetValues<FailureMode>())
            if (failure != FailureMode.None) Assert.False(InventionSystem.Serves(InventionSystem.Score(quick with { Failure = failure })), failure.ToString());
    }

    [Fact]
    public void What_pulls_no_more_than_the_arms_does_not_serve_however_quick_it_is()
    {
        Haulage Pull(long capacityG, int minutes) => new(FailureMode.None, default, 1_000, capacityG, 0, capacityG, 0, minutes);
        long arms = Rules.FootCarryKg * 1000L;
        Assert.False(InventionSystem.Serves(HaulInvention.Score(Pull(arms, 1), Mind, Rules)));
        Assert.True(InventionSystem.Serves(HaulInvention.Score(Pull(arms + 1, 2_000_000), Mind, Rules)));
    }

    /// <summary>A vila inteira com pressa de atravessar, num mundo em que amarrar e encaixar demora vinte vezes mais: alguém tenta mesmo assim.</summary>
    [Fact]
    public void People_try_what_they_believe_in_even_when_building_takes_long()
    {
        var (world, clock) = ScenarioRunner.Create(2, inventionRules: InventionWorldTests.Eager with { JointMinutes = [.. Rules.JointMinutes.Select(m => 20 * m)] }, costWeights: ScenarioRunner.RegionalCostWeights);
        foreach (var npc in world.Npcs.Where(n => n.AgeYears(world.CurrentDate) >= 18))
            world.Invention!.PutMind(new InventionMind(npc.Id.Value, 900, 0, 0, 0, FailureMode.None, null, 0));
        clock.Run(world, 40 * world.Calendar.HoursPerDay);
        string seen = $"descartadas {world.InventionTally.IdeasDiscarded}, tentadas {world.InventionTally.Attempts}";
        Assert.True(world.InventionTally.IdeasDiscarded > 0, seen); // o que se acha que não funciona continua descartado
        Assert.True(world.InventionTally.Attempts > 0, seen);
    }
}
