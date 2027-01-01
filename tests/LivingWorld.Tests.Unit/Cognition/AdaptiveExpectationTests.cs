using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cognition;

public class AdaptiveExpectationTests
{
    [Theory]
    [InlineData(32, 48, 33, 33)]
    [InlineData(32, -96, 28, 16)]
    [InlineData(-32, 96, -28, -16)]
    [InlineData(32, 32, 32, 32)]
    public void Small_errors_are_stable_and_reversals_move_faster(int initial, int reward, int normal, int adaptive)
    {
        short Updated(bool enabled)
        {
            var (world, _) = ScenarioRunner.Create(42);
            world.UseBrain(BrainRules.Default with { AdaptiveExpectations = enabled });
            world.ForecastProbe = new WorldState.ForecastErrors();
            var npc = world.Npcs.First(n => n.IsAlive);
            void Experience(int result)
            {
                BrainMechanic.Remember(npc, ActionType.Work, [0, 1, 0, 0, 0, 0, 0, 0]);
                BrainMechanic.Learn(world, npc, ActionType.Work, result);
            }

            Experience(initial);
            Assert.Equal(0, world.ForecastProbe.Samples);
            Experience(reward);
            Assert.Equal(1, world.ForecastProbe.Samples);
            Assert.Equal(Math.Abs(reward - initial), world.ForecastProbe.Total);
            Assert.Null(npc.Brain!.PendingAction);
            return npc.Brain.ActionMeans[(int)ActionType.Work];
        }

        Assert.Equal(normal, Updated(false));
        Assert.Equal(adaptive, Updated(true));
    }

    [Fact]
    public void A_repeated_reversal_overcomes_an_optimistic_expectation_without_copying_one_bad_result()
    {
        var (world, _) = ScenarioRunner.Create(42);
        world.UseBrain(BrainRules.Default with { AdaptiveExpectations = true });
        var npc = world.Npcs.First(n => n.IsAlive);
        for (int i = 0; i <= 12; i++)
        {
            BrainMechanic.Remember(npc, ActionType.Buy, [0, 1, 0, 0, 0, 0, 0, 0]);
            BrainMechanic.Learn(world, npc, ActionType.Buy, i == 0 ? 32 : -96);
            if (i == 1) Assert.True(npc.Brain!.ActionMeans[(int)ActionType.Buy] > 0);
        }

        Assert.True(npc.Brain!.ActionMeans[(int)ActionType.Buy] < 0);
        Assert.True(npc.Brain.GainOf(ActionType.Buy, 1) < 0);
    }

    [Fact]
    public void Scenario_and_snapshot_keep_the_rule_but_never_the_probe()
    {
        var (world, clock) = ScenarioRunner.Create(77);
        Assert.DoesNotContain("AdaptiveExpectations", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
        var parsed = ScenarioWorldRules.ReadBrain(new() { ["AdaptiveExpectations"] = true });
        Assert.True(parsed.IsSuccess, parsed.Error);
        world.UseBrain(parsed.Value);
        world.ForecastProbe = new WorldState.ForecastErrors();
        clock.Run(world, 72);
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(copy.BrainRules!.AdaptiveExpectations);
        Assert.Null(copy.ForecastProbe);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(copy, 72);
        clock.Run(world, 72);
        Assert.True(world.ForecastProbe.Samples > 0);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void Every_share_keeps_its_saved_bits_and_decoded_weight()
    {
        var brain = BrainState.Neutral();
        Span<short> shares = stackalloc short[BrainState.Groups];
        shares.Clear();
        for (int value = short.MinValue; value <= short.MaxValue; value++)
        {
            shares[0] = (short)value;
            brain.Remember(ActionType.Buy, shares);
            int code = (int)Math.Round(Math.Clamp(value, -1000, 1000) * 31 / 1000.0, MidpointRounding.AwayFromZero);
            Assert.Equal(code & 63, brain.Pending & 63);
            Assert.Equal((int)Math.Round(code * 1000.0 / 31, MidpointRounding.AwayFromZero), brain.ShareOf(0));
        }
    }
}
