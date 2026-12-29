namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#521 (AD-371): o século dividido entre runners da noite. Cada runner simula as seeds do seu shard e grava as corridas;
/// o job final lê as 20 (<see cref="DefaultVillageCentury"/>). Aqui: a ida e volta da corrida pelo arquivo é exata e o shard
/// escolhe as seeds certas.</summary>
public class DefaultVillageCenturyShardTests
{
    /// <summary>O passo do runner de shard: sem <c>LW_CENTURY_SHARD</c> não faz nada (roda como no-op nas outras suítes).</summary>
    [Fact]
    [Trait("Category", "CenturyShard")]
    public void Simulate_this_shard_of_the_century_and_write_its_runs()
    {
        if (DefaultVillageCentury.ShardSpec is not { } shard) return;
        string dir = DefaultVillageCentury.RunsDir ?? throw new InvalidOperationException("LW_CENTURY_SHARD sem LW_CENTURY_DIR");
        var seeds = DefaultVillageCentury.SimulateShardTo(shard, dir);
        Assert.NotEmpty(seeds);
        Assert.All(seeds, seed => Assert.True(File.Exists(DefaultVillageCentury.FileOf(dir, seed))));
    }

    [Fact]
    public void A_run_survives_the_file_bit_for_bit()
    {
        var run = new DefaultVillageCentury.Run(
            7, [100, 99, 0], [0.1 + 0.2, double.Epsilon, 1e-300], [0, 3, 11],
            GateVitalityDifference: -0.012345678901234567, GateOpennessDifference: Math.PI / 3, GateHash: "abc123",
            CenturySelfDifference: 0, CenturyOpennessSelfDifference: -0.0,
            FamilyLife: new FamilyLifeScenarioTests.Observed(1, 2, 0, 0, 5), SkillCurve: new SkillByAgeScenarioTests.Curve(0, 12.5, 2.0 / 3),
            Children60: 31, Employed60: 40, Diseases: new(9, 2, 5, 1, 7, 4, 2, 6, 300, 21), Care: new(7, 8.1, 5.05, 1.9, 6.3, 7.2, 7.7, 14, 2),
            Mind: new DefaultVillageCentury.MindOutcome(3, 101.5, 0.1 + 0.2, 2000.5, [18.1, 17.9]),
            DeathsByMonth: [3, 1, 2], SickByMonth: [9, 0, 4]);

        var back = DefaultVillageCentury.Deserialize(DefaultVillageCentury.Serialize(run));

        Assert.Equal(run.Seed, back.Seed);
        Assert.Equal(run.Alive, back.Alive);
        Assert.Equal(run.VitalityCv.Select(BitConverter.DoubleToInt64Bits), back.VitalityCv.Select(BitConverter.DoubleToInt64Bits));
        Assert.Equal(run.LaborMoves, back.LaborMoves);
        Assert.Equal(BitConverter.DoubleToInt64Bits(run.GateVitalityDifference), BitConverter.DoubleToInt64Bits(back.GateVitalityDifference));
        Assert.Equal(BitConverter.DoubleToInt64Bits(run.GateOpennessDifference), BitConverter.DoubleToInt64Bits(back.GateOpennessDifference));
        Assert.Equal(run.GateHash, back.GateHash);
        Assert.Equal(run.FamilyLife, back.FamilyLife);
        Assert.Equal(run.Care, back.Care);
        Assert.Equal(run.SkillCurve, back.SkillCurve);
        Assert.Equal((run.Children60, run.Employed60), (back.Children60, back.Employed60));
        Assert.Equal(run.Mind.TraitSpread, back.Mind.TraitSpread);
        Assert.Equal(run.Mind, back.Mind with { TraitSpread = run.Mind.TraitSpread });
        Assert.Equal(run.DeathsByMonth, back.DeathsByMonth);
        Assert.Equal(run.SickByMonth, back.SickByMonth);
        Assert.Equal(run.Diseases, back.Diseases);
    }

    [Fact]
    public void Four_shards_cover_the_twenty_seeds_once_each()
    {
        var shards = Enumerable.Range(0, 4).Select(k => DefaultVillageCentury.SeedsOf($"{k}/4")).ToArray();

        Assert.All(shards, seeds => Assert.Equal(5, seeds.Length));
        Assert.Equal(Enumerable.Range(1, DefaultVillageCentury.Seeds).Select(s => (ulong)s), shards.SelectMany(s => s).Order());
        Assert.Equal(Enumerable.Range(1, DefaultVillageCentury.Seeds).Select(s => (ulong)s), DefaultVillageCentury.SeedsOf("0/1"));
        int first = DefaultVillageCentury.Seeds + 1, last = FamilyDiversityCalibrationTests.GateSeeds;
        Assert.Equal(Enumerable.Range(first, last - first + 1).Select(s => (ulong)s),
            Enumerable.Range(0, 4).SelectMany(k => DefaultVillageCentury.SeedsOf($"{k}/4", first, last)).Order());
        foreach (var bad in new[] { "4/4", "-1/4", "1/0", "x", "1/2/3" })
            Assert.Throws<ArgumentException>(() => DefaultVillageCentury.SeedsOf(bad));
    }
}
