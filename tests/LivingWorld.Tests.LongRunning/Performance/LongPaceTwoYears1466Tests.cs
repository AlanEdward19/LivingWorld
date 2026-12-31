using LivingWorld.Api.Realtime;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Cities;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1466: dois anos da vila do menu pelo laço da API, no «Máximo» com gente olhando e no pulo de sempre, um tick por ciclo: o mesmo mundo.</summary>
public class LongPaceTwoYears1466Tests
{
    [Fact]
    public void Two_years_at_the_most_and_two_years_step_by_step_are_the_same_world()
    {
        string fast = Run(paced: true, out long people), slow = Run(paced: false, out long again);
        Assert.Equal(fast, slow);
        Assert.Equal(people, again);
    }

    private static string Run(bool paced, out long people)
    {
        using var api = new LivingWorldApiFactory();
        var services = api.Services;
        var (world, loaded) = MenuWorlds.Load("vila-pequena", 1466);
        var library = services.GetRequiredService<SavedWorldLibrary>();
        var host = services.GetRequiredService<SimulationHost>();
        var loop = services.GetRequiredService<TickLoopService>();
        lock (library.Gate)
        {
            services.GetRequiredService<WorldHost>().Replace(world, new WorldClock(loaded.Systems, loaded.MaxIterationsPerTick, services.GetRequiredService<BufferingWorldEventSink>()));
            library.Save(world);
        }
        host.ResetRhythmOverrides();
        host.SetObserverSpeed(paced ? -6 : SimulationHost.SkipRung);
        host.Resume();
        Action leave = paced ? services.GetRequiredService<RealtimeGateway>().SubscribeChannel(new VisualScope(VisualScopeKind.World, "")).Item2 : () => { };
        long end = world.CurrentDate.TotalHours + 2 * world.Calendar.HoursPerYear;
        // a fatia termina onde o relógio da máquina mandar: o fim exato vem de um em um
        while (paced && end - world.CurrentDate.TotalHours > 24 * 30) Assert.NotNull(loop.RunLongSlice());
        while (world.CurrentDate.TotalHours < end) loop.RunOneCycle();
        leave();
        Assert.Equal(end, world.CurrentDate.TotalHours);
        people = world.AliveNpcIndex.Alive.Count;
        return WorldSnapshot.CanonicalHash(world);
    }
}
