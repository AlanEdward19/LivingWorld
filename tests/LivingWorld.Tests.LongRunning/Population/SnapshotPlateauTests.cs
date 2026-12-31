using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#156: o snapshot não cresce com a idade do mundo. Lê o século compartilhado (20 seeds × 100 anos).</summary>
[Trait("Category", "Century")]
public class SnapshotPlateauTests
{
    private static SnapshotPlateau.Baseline Century() =>
        SnapshotPlateau.Summarize(DefaultVillageCentury.Runs.Select(run => run.Snapshot).ToArray());

    [Fact]
    [Trait("Category", "Scenario")]
    public void No_snapshot_section_grows_with_the_age_of_the_world_over_twenty_centuries()
    {
        if (Environment.GetEnvironmentVariable(SnapshotPlateau.RecordVariable) == "1")
        {
            SnapshotPlateau.Record(Century());
            return;
        }

        if (Environment.GetEnvironmentVariable(SnapshotPlateau.RecordVariable) is { Length: > 0 } sections)
            SnapshotPlateau.Record(SnapshotPlateau.With(SnapshotPlateau.Recorded(), Century(), sections.Split(','), Environment.GetEnvironmentVariable("LW_RECORD_WHY_SNAPSHOT_PLATEAU")));

        var failures = SnapshotPlateau.Verdict(Century(), SnapshotPlateau.Recorded());
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>Par de mutação: a mesma seed sem o arquivo frio (a compactação dos mortos antigos) tem de reprovar contra ela
    /// mesma com ele. Anos 20 a 50, em que só o sem arquivo acumula mortos.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Turning_the_cold_archive_off_breaks_the_plateau()
    {
        const int from = 20, to = 50;
        var shared = DefaultVillageCentury.Runs[0];
        var (world, _) = ScenarioRunner.Create(shared.Seed, familyRules: ScenarioRunner.LateMarriageFamilyRules);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(system => system is not ColdArchiveSystem).ToArray());
        var samples = new List<SnapshotPlateau.Sample>();
        for (int year = SnapshotPlateau.SampleYears; year <= to; year += SnapshotPlateau.SampleYears)
        {
            clock.Run(world, SnapshotPlateau.SampleYears * world.Calendar.HoursPerYear);
            samples.Add(SnapshotPlateau.Observe(world, year));
        }

        var failures = SnapshotPlateau.Verdict(
            SnapshotPlateau.Summarize([samples], from, to), SnapshotPlateau.Summarize([shared.Snapshot], from, to));

        Assert.Contains(failures, failure => failure.StartsWith("Npcs cresce", StringComparison.Ordinal));
    }
}
