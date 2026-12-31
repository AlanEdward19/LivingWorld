using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#194: a vila pequena com poço por cem anos em vinte sementes: ninguém morre de sede e nenhuma vila acaba.
/// Roda na suíte <c>well-century</c> do verify.sh, um runner só para ela na noite (#583).</summary>
[Trait("Baseline", "WellCentury")]
public class WellCenturyTests
{
    private sealed class Count : IWorldEventSink
    {
        public int Thirst { get; private set; }
        public int WaterWorks { get; private set; }
        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Dehydration) Thirst++;
            if (evt.Kind == WorldEventKind.BuildWorkDone && evt.Payload.Split('|')[2] is "poco" or "chafariz") WaterWorks++;
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_century_with_wells_has_no_death_of_thirst_and_no_empty_village()
    {
        var rows = new (int Alive, int Thirst, int Works)[20];
        Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var (world, menu) = MenuWorlds.Load("vila-pequena", (ulong)i + 1);
            var count = new Count();
            var clock = new WorldClock(menu.Systems, menu.MaxIterationsPerTick, count);
            for (int year = 0; year < 100 && world.AliveNpcIndex.Alive.Count > 0; year++) clock.Run(world, world.Calendar.HoursPerYear);
            rows[i] = (world.AliveNpcIndex.Alive.Count, count.Thirst, count.WaterWorks);
        });
        string table = string.Join("\n", rows.Select((r, i) => $"s{i + 1}: vivos={r.Alive} sede={r.Thirst} obras-de-água={r.Works}"));
        Assert.True(rows.All(r => r.Alive > 0), table);
        Assert.True(rows.All(r => r.Thirst == 0), table);
        Assert.True(rows.Count(r => r.Works > 0) >= 15, table); // sem poço nenhum o teste não mede nada
    }
}
