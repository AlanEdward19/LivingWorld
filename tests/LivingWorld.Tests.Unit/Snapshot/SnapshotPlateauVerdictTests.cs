using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#156: a conta do sensor de platô, sem simular um século: seção parada passa, seção que cresce com a idade do mundo
/// reprova com o nome dela, e população que cresce sozinha não conta como idade.</summary>
public class SnapshotPlateauVerdictTests
{
    private static SnapshotPlateau.Sample[] Run(Func<int, int> alive, Func<int, int, long> section, Func<int, int, int>? pairs = null) =>
        Enumerable.Range(1, 20).Select(i => i * SnapshotPlateau.SampleYears).Select(year => new SnapshotPlateau.Sample(
            year, alive(year), 0, 0, pairs?.Invoke(year, alive(year)) ?? 20 * alive(year),
            new Dictionary<string, long> { ["Livro"] = section(year, alive(year)) })).ToArray();

    [Fact]
    public void A_section_that_follows_the_population_is_a_plateau()
    {
        var measured = SnapshotPlateau.Summarize([Run(year => 200 + year, (_, alive) => 50L * alive)]);

        Assert.Equal(0, measured.Sections["Livro"].SlopePerYear);
        Assert.Empty(SnapshotPlateau.Verdict(measured, measured));
    }

    [Fact]
    public void A_section_that_grows_with_the_age_of_the_world_fails_and_is_named()
    {
        var steady = SnapshotPlateau.Summarize([Run(_ => 200, (_, alive) => 50L * alive)]);
        var growing = SnapshotPlateau.Summarize([Run(_ => 200, (year, alive) => 50L * alive + 100L * (year - 75))]);

        var failure = Assert.Single(SnapshotPlateau.Verdict(growing, steady));
        Assert.StartsWith("Livro cresce com a idade do mundo", failure);
        Assert.Empty(SnapshotPlateau.Verdict(growing, growing));
    }

    [Fact]
    public void A_new_growing_section_and_a_doubled_section_fail()
    {
        var steady = SnapshotPlateau.Summarize([Run(_ => 200, (_, alive) => 50L * alive)]);
        var none = steady with { Sections = [] };
        var growing = SnapshotPlateau.Summarize([Run(_ => 200, (year, _) => 100L * year)]);
        var doubled = SnapshotPlateau.Summarize([Run(_ => 200, (_, alive) => 100L * alive)]);

        Assert.Contains(SnapshotPlateau.Verdict(growing, none), f => f.StartsWith("Livro cresce", StringComparison.Ordinal));
        Assert.StartsWith("Livro pesa mais", Assert.Single(SnapshotPlateau.Verdict(doubled, steady)));
    }

    [Fact]
    public void Relationships_that_pile_up_per_living_person_fail()
    {
        var steady = SnapshotPlateau.Summarize([Run(_ => 200, (_, alive) => 50L * alive)]);
        var piling = SnapshotPlateau.Summarize([Run(_ => 200, (_, alive) => 50L * alive, (year, alive) => (10 + year / 5) * alive)]);

        Assert.StartsWith("Relações por pessoa viva crescem", Assert.Single(SnapshotPlateau.Verdict(piling, steady)));
    }

    [Fact]
    public void A_section_that_varies_between_seeds_gets_the_slack_its_own_noise_asks_for()
    {
        SnapshotPlateau.Sample[] Tilted(int slope) => Run(_ => 200, (year, alive) => 50L * alive + slope * (year - 75L));
        var noisy = SnapshotPlateau.Summarize([Tilted(-60), Tilted(60), Tilted(0)]);
        var quiet = SnapshotPlateau.Summarize([Tilted(0), Tilted(0), Tilted(0)]);
        var measured = SnapshotPlateau.Summarize([Tilted(40)]);

        Assert.Empty(SnapshotPlateau.Verdict(measured, noisy));
        Assert.NotEmpty(SnapshotPlateau.Verdict(measured, quiet));
    }

    /// <summary>A medida de agora também sai de um sorteio de 20 vilas: a folga soma o erro dela ao da gravação. Os números são os da seção Ground no
    /// século (#150): 0,30% ± 0,08% contra −0,07% ± 0,10%. Crescimento de verdade, ou medida sem ruído, continua reprovando.</summary>
    [Fact]
    public void The_slack_counts_the_noise_of_the_measure_as_well_as_the_noise_of_the_record()
    {
        static SnapshotPlateau.Baseline Ground(double slope, double error) => new(new(30, 0, 0), new() { ["Ground"] = new(900, slope, error) });
        var recorded = Ground(-0.00071, 0.00097);

        Assert.Empty(SnapshotPlateau.Verdict(Ground(0.00299, 0.00084), recorded));
        Assert.NotEmpty(SnapshotPlateau.Verdict(Ground(0.00299, 0), recorded));
        Assert.NotEmpty(SnapshotPlateau.Verdict(Ground(0.0045, 0.00084), recorded));
    }

    /// <summary>A folga não cresce sem fim com o ruído de agora: a mesma subida de 1,2% ao ano reprova tanto com a medida no teto do erro como com uma dez vezes mais ruidosa.</summary>
    [Theory]
    [InlineData(SnapshotPlateau.LargestErrorNow)]
    [InlineData(10 * SnapshotPlateau.LargestErrorNow)]
    public void A_noisier_measure_does_not_buy_more_slack_than_the_ceiling(double error)
    {
        static SnapshotPlateau.Baseline Ground(double slope, double error) => new(new(30, 0, 0), new() { ["Ground"] = new(900, slope, error) });
        Assert.NotEmpty(SnapshotPlateau.Verdict(Ground(0.012, error), Ground(0, 0.001)));
        Assert.Empty(SnapshotPlateau.Verdict(Ground(0.009, error), Ground(0, 0.001)));
    }

    /// <summary>Mapa, clima e regras não acompanham a população: a vila que encolhe não faz a seção crescer, nem a vila menor a faz pesar mais.
    /// O total que sobe reprova.</summary>
    [Fact]
    public void A_section_of_fixed_size_is_judged_by_its_whole_and_not_by_person()
    {
        var before = SnapshotPlateau.Summarize([Run(year => 200 + year, (_, _) => 40_000)]);
        var shrinking = SnapshotPlateau.Summarize([Run(year => 200 - year, (_, _) => 40_100)]);
        var heavier = SnapshotPlateau.Summarize([Run(year => 200 + year, (_, _) => 60_000)]);

        Assert.Equal(40_000, before.Sections["Livro"].FixedBytes);
        Assert.Empty(SnapshotPlateau.Verdict(shrinking, before));
        Assert.StartsWith("Livro pesa mais", Assert.Single(SnapshotPlateau.Verdict(heavier, before)));
        Assert.Null(SnapshotPlateau.Summarize([Run(year => 200 + year, (_, alive) => 50L * alive)]).Sections["Livro"].FixedBytes);
    }
}
