using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#1197: numa carestia forçada (a colheita rende 2,2 por semente), o socorro do celeiro (#191) tem de salvar gente nos mundos do menu. Com
/// ele a <c>vila-pequena</c> perdia mais gente de fome do que sem: as famílias largavam a cidade do celeiro, cada fazenda soltava a ração da cidade
/// inteira, e quem ceifava morria de fome com a semente guardada. Pareado, a mesma semente com e sem o bloco. O relatório de 24 sementes é o
/// <c>MenuWorldsYearsReport</c> (<c>LW_MENU_YIELD</c>, <c>LW_DEARTH</c>).</summary>
[Trait("Category", "Scenario")]
public class MenuWorldsDearth1197Tests
{
    private const double DearthYield = 2.2;

    [Theory]
    [InlineData("vila-pequena", 5, 50)] // com 10 sementes uma só vila, a da semente 8, decidia o resultado (main 18 contra 68, fatia 28 contra 35); em 50, 85 contra 290 e 73 contra 241
    [InlineData("cidade-media", 5, 10)]
    public void In_a_forced_dearth_the_granary_kitchen_saves_people_and_no_village_dies_out(string period, int years, int seeds)
    {
        var on = new int[seeds];
        var off = new int[seeds];
        var alive = new int[seeds];
        Parallel.For(0, 2 * seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            int s = i / 2;
            var (starved, left) = Starved(period, (ulong)s + 1, years, kitchen: i % 2 == 0);
            (i % 2 == 0 ? on : off)[s] = starved;
            if (i % 2 == 0) alive[s] = left;
        });
        Assert.True(off.Sum() >= 20, $"a carestia do controle não matou de fome: {off.Sum()}");
        Assert.True(on.Sum() * 2 < off.Sum(), $"{period}: {string.Join(",", on)} de fome com o socorro, {string.Join(",", off)} sem");
        Assert.All(alive, left => Assert.True(left > 0));
    }

    private static (int Starved, int Alive) Starved(string period, ulong seed, int years, bool kitchen)
    {
        var (world, baseClock) = MenuWorlds.Load(period, seed, root => { if (!kitchen) root.Remove("Dearth"); });
        Assert.Equal(kitchen, world.DearthRules?.Kitchen is not null);
        world.AgricultureRules = world.AgricultureRules with { YieldPerSeed = DearthYield };
        var deaths = new Deaths();
        new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, deaths).Run(world, years * world.Calendar.HoursPerYear);
        return (deaths.Starved, world.AliveNpcIndex.Alive.Count);
    }

    private sealed class Deaths : IWorldEventSink
    {
        public int Starved;

        public void Record(WorldEvent evt)
        {
            if (evt.SourceSystem == YearEventTally.DeathSource && evt.Kind == WorldEventKind.Starvation) Starved++;
        }
    }
}
