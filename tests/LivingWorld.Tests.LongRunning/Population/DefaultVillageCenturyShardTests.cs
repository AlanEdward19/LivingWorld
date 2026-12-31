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

    /// <summary>#1393: as épocas do catálogo também se simulam por shard; o século só as julga.</summary>
    [Fact]
    [Trait("Category", "CenturyShard")]
    public void Simulate_this_shard_of_the_epochs_and_write_its_worlds()
    {
        if (DefaultVillageCentury.ShardSpec is not { } shard) return;
        string dir = DefaultVillageCentury.RunsDir ?? throw new InvalidOperationException("LW_CENTURY_SHARD sem LW_CENTURY_DIR");
        Assert.All(EpochDemographyTests.SimulateShardTo(shard, dir), file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void Eight_shards_cover_every_epoch_and_seed_once_each()
    {
        var all = EpochDemographyTests.WorldsOf("0/1");
        Assert.Equal(EpochDemographyTests.EpochIds().Length * 20, all.Length);
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.Equal(all.Order(), Enumerable.Range(0, 8).SelectMany(k => EpochDemographyTests.WorldsOf($"{k}/8")).Order());
    }

    /// <summary>O mundo gravado e lido é, bit a bit, o mesmo mundo simulado de novo sem arquivo. São 25 anos porque o primeiro parto só conta o de mãe nascida no mundo: na
    /// primeira época ele vem aos 18 anos e meio em média, e com menos de 16 anos de mundo não há nenhum.</summary>
    [Fact]
    public void An_epoch_world_read_from_its_file_is_the_one_simulated_directly()
    {
        string epoch = EpochDemographyTests.WorldsOf("0/1")[0].Epoch, dir = Directory.CreateTempSubdirectory("lw-epoch").FullName;
        try
        {
            EpochDemographyTests.Life saved = null!, direct = null!;
            Parallel.Invoke(() => saved = EpochDemographyTests.Live(epoch, 3, years: 25), () => direct = EpochDemographyTests.Live(epoch, 3, years: 25));
            EpochDemographyTests.Write(dir, saved);
            var read = EpochDemographyTests.Read(dir, epoch, 3);
            Assert.True(direct.PersonYears > 0 && direct.Births > 0 && direct.FirstBirths.Length > 0,
                $"a prova ficaria vazia: pessoas-ano {direct.PersonYears}, nascimentos {direct.Births}, primeiros partos {direct.FirstBirths.Length}");
            Assert.Equal((direct.Epoch, direct.Seed, direct.Alive, direct.Births), (read.Epoch, read.Seed, read.Alive, read.Births));
            Assert.Equal(BitConverter.DoubleToInt64Bits(direct.PersonYears), BitConverter.DoubleToInt64Bits(read.PersonYears));
            Assert.Equal(direct.DeathsByAge, read.DeathsByAge);
            Assert.Equal(direct.ExposureByAge.Select(BitConverter.DoubleToInt64Bits), read.ExposureByAge.Select(BitConverter.DoubleToInt64Bits));
            Assert.Equal(direct.FirstBirths.Select(BitConverter.DoubleToInt64Bits), read.FirstBirths.Select(BitConverter.DoubleToInt64Bits));
        }
        finally { Directory.Delete(dir, recursive: true); }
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

    [Theory]
    [InlineData(4)]
    [InlineData(8)] // a noite da CI (#1393)
    public void The_shards_cover_the_twenty_seeds_once_each(int count)
    {
        var shards = Enumerable.Range(0, count).Select(k => DefaultVillageCentury.SeedsOf($"{k}/{count}")).ToArray();

        Assert.All(shards, seeds => Assert.InRange(seeds.Length, 20 / count, (20 + count - 1) / count));
        Assert.Equal(Enumerable.Range(1, DefaultVillageCentury.Seeds).Select(s => (ulong)s), shards.SelectMany(s => s).Order());
        Assert.Equal(Enumerable.Range(1, DefaultVillageCentury.Seeds).Select(s => (ulong)s), DefaultVillageCentury.SeedsOf("0/1"));
        int first = DefaultVillageCentury.Seeds + 1, last = FamilyDiversityCalibrationTests.GateSeeds;
        Assert.Equal(Enumerable.Range(first, last - first + 1).Select(s => (ulong)s),
            Enumerable.Range(0, count).SelectMany(k => DefaultVillageCentury.SeedsOf($"{k}/{count}", first, last)).Order());
        foreach (var bad in new[] { "4/4", "-1/4", "1/0", "x", "1/2/3" })
            Assert.Throws<ArgumentException>(() => DefaultVillageCentury.SeedsOf(bad));
    }
}
