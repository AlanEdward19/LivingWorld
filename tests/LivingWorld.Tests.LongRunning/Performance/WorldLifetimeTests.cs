using System.Runtime.CompilerServices;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Performance;

public class WorldLifetimeTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Simulate()
    {
        var (world, clock) = ScenarioRunner.Create(42);
        clock.Run(world, world.Calendar.HoursPerDay);
        return new WeakReference(world);
    }

    [Fact]
    public void Decision_caches_release_a_discarded_village_on_the_same_thread()
    {
        var reference = Simulate();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(reference.IsAlive);
    }
}
