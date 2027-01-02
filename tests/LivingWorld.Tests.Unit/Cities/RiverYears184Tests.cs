using LivingWorld.Domain.History;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#184: a vila cortada por um rio fundo (lavoura do outro lado, vau longe ao sul), quinze anos, a mesma vila com e sem a água funda: fome,
/// nascimentos e casa → trabalho. São 60 sementes; <c>LW_RIVER_SEEDS=40</c> refaz a medida registrada em <c>docs/domain/river-crossing.md</c>.</summary>
public class RiverYears184Tests(ITestOutputHelper output)
{
    private readonly record struct Years(int Alive, int Hunger, double BirthsPer1000, double CommuteMin, int BridgeCells);

    private static Years Live(ulong seed, bool deep, int years)
    {
        var (world, made) = RiverVillage.Load(seed, deep);
        var tally = new DemographyTally(world);
        var clock = new WorldClock(made.Systems, made.MaxIterationsPerTick, tally);
        for (int month = 0; month < years * world.Calendar.MonthsPerYear && world.AliveNpcIndex.Alive.Count > 0; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            tally.SampleMonth();
        }
        var state = StreetRoutes.StateOf(world);
        return new(world.AliveNpcIndex.Alive.Count, world.Facts.Count(f => f.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration),
            1000 * tally.Births / Math.Max(1, tally.PersonYears), CommuteReport.Measure(world).MeanMinutes,
            Enumerable.Range(0, state.Water.Length).Count(i => state.Water[i] && state.Net[i]));
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void A_village_cut_by_a_deep_river_lives_fifteen_years_as_well_as_the_one_that_wades_anywhere()
    {
        ulong seeds = ulong.TryParse(Environment.GetEnvironmentVariable("LW_RIVER_SEEDS"), out ulong n) ? n : 60; // #1428: com 20, as seeds 1 a 20 acusavam um rio que as 40 seguintes desmentem (nascimentos -1,7 ± 1,6; nas 60, -0,1 ± 0,9)
        var pairs = ParallelSeeds.Map(1, seeds, seed => (Wade: Live(seed, false, 15), Deep: Live(seed, true, 15)));
        foreach (var (w, d) in pairs)
            output.WriteLine(FormattableString.Invariant($"vivos {w.Alive}>{d.Alive} fome {w.Hunger}>{d.Hunger} nasc {w.BirthsPer1000:F1}>{d.BirthsPer1000:F1} casa-trabalho {w.CommuteMin:F2}>{d.CommuteMin:F2} ponte {d.BridgeCells}"));

        Assert.All(pairs, p => Assert.True(p.Deep.Alive > 0 && p.Deep.BridgeCells >= RiverVillage.RiverWidth));
        Assert.True(UpperBound([.. pairs.Select(p => p.Deep.BirthsPer1000 - p.Wade.BirthsPer1000)]) > 0, "nascem menos crianças com o rio fundo");
        Assert.True(LowerBound([.. pairs.Select(p => (double)(p.Deep.Hunger - p.Wade.Hunger))]) <= 0, "morre mais gente de fome com o rio fundo");
        Assert.True(pairs.Average(p => p.Deep.CommuteMin) < 1.5 * pairs.Average(p => p.Wade.CommuteMin), "a ponte não encurtou a volta");
    }

    private static double UpperBound(double[] d) => d.Average() + Margin(d);

    private static double LowerBound(double[] d) => d.Average() - Margin(d);

    /// <summary>Meia largura do intervalo de 95% da média pareada (t de Student, 19 graus de liberdade ou mais).</summary>
    private static double Margin(double[] d)
    {
        double mean = d.Average();
        return 2.093 * Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Length - 1) / d.Length);
    }
}
