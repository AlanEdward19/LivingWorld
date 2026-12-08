using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>AD-287 (#245): a decisão sem rastro reescreve a mesma vida interior de NPC em NPC; o que a pontuação lê (humor, lembrança
/// de fome, hormônios) é o mesmo da instância nova de cada um, e a calma continua sem vida interior.</summary>
public class InnerLifeReuseTests
{
    [Fact]
    public void Reused_inner_life_reads_the_same_values_as_a_fresh_one_for_every_npc()
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 200);
        clock.Run(world, 24 * 60);
        long tick = world.CurrentDate.TotalHours;
        var spare = new InnerLifeSnapshot(default, 0);
        int weighed = 0;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive))
        {
            var fresh = DecisionContextBuilder.BuildInnerLife(world, npc, tick);
            var reused = DecisionContextBuilder.BuildInnerLife(world, npc, tick, spare);
            Assert.Equal(fresh is null, reused is null);
            if (fresh is null) continue;
            weighed++;
            Assert.Same(spare, reused);
            Assert.Equal((fresh.Mood, fresh.FamineMemory, fresh.Hormones), (reused!.Mood, reused.FamineMemory, reused.Hormones));
        }
        Assert.True(weighed > 0);
    }
}
