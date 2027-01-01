using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>O aceite da #690 que pede tempo longo, disco de verdade ou outro processo.</summary>
[Trait("Speed", "Slow")]
public class MultiverseAcceptanceTests
{
    [Fact]
    public void Mother_stays_byte_for_byte_the_same_during_ten_years_of_a_child() => Assert.Null(MotherWatch.LiveTheChild(10 * 360));

    /// <summary>#1069: a escrita indevida que se desfaz logo depois não passa, e o teste diz em que dia foi.</summary>
    [Fact]
    public void Write_on_the_mother_that_is_undone_is_caught_on_its_day() =>
        Assert.StartsWith("dia 47: UPDATE ", MotherWatch.LiveTheChild(60, (day, watch) =>
        {
            if (day != 47) return;
            foreach (string table in watch.Tables)
            {
                watch.Run($"UPDATE \"{table}\" SET BranchId = 7 WHERE BranchId = 0");
                watch.Run($"UPDATE \"{table}\" SET BranchId = 0 WHERE BranchId = 7");
            }
        }), StringComparison.Ordinal);

    [Fact]
    public async Task Same_branching_in_two_processes_gives_the_same_line()
    {
        string[] runs = await Task.WhenAll(new[] { "voltar-1", "voltar-1", "voltar-2" }
            .Select(intervention => Task.Run(() => WorkersProcess.RunDigest($"branch-hash 690 20 8 40 {intervention}"))));
        Assert.Equal(runs[0], runs[1]);
        Assert.Equal(runs[0].Split(';')[0], runs[2].Split(';')[0]); // a mesma mãe
        Assert.NotEqual(runs[0].Split(';')[1], runs[2].Split(';')[1]);
    }
}
