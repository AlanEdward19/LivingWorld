using LivingWorld.Tests.Shared;
using LivingWorld.Workers;

namespace LivingWorld.Tests.LongRunning.Emergence;

/// <summary>#96 na vila inteira: os ofícios nascem do que as pessoas viveram, iguais em dois processos, e só com o bloco ligado.</summary>
public class EmergentTradesTests
{
    private const int Years = 13;

    [Fact]
    public void Two_processes_of_the_same_seed_give_birth_to_the_same_trades_and_the_switch_changes_the_world()
    {
        string[] runs = new string[4];
        string[] arguments = [$"trade-probe 1 1 {Years}", $"trade-probe 1 1 {Years}", $"trade-probe 1 1 {Years} off", $"trade-probe 2 1 {Years}"];
        Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = ParallelSeeds.Degree }, i => runs[i] = WorkersProcess.RunDigest(arguments[i]));

        Assert.Equal(runs[0], runs[1]);
        Assert.NotEqual("", Trades(runs[0]));
        Assert.Equal("", Trades(runs[2]));
        Assert.NotEqual(Hash(runs[0]), Hash(runs[2]));
        Assert.NotEqual("", Trades(runs[3]));
        Assert.NotEqual(Trades(runs[0]).Split('@')[0], Trades(runs[3]).Split('@')[0]); // outra seed, outros ids para a mesma prática
    }

    [Fact]
    public void Most_villages_see_a_trade_born_within_a_generation_and_none_in_the_first_years()
    {
        var digests = ParallelSeeds.Map(11UL, 18UL, seed => TradeProbeCommand.Digest(seed, Years, new()));
        Assert.True(digests.Count(d => Trades(d) != "") >= 6, string.Join('\n', digests));
        Assert.All(digests.Where(d => Trades(d) != ""), d => Assert.True(int.Parse(Trades(d).Split('@')[1].Split(':')[0]) >= 5, d)); // cinco anos de prática no mínimo
    }

    private static string Hash(string digest) => digest.Split(';')[1];

    private static string Trades(string digest) => digest.Split(';')[^1];
}
