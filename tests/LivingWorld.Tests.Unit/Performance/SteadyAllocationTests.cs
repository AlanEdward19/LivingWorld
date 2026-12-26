using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#583: a medida de alocação ignora o que não se repete, e só isso.</summary>
public class SteadyAllocationTests
{
    private const double Limit = 100;

    private static (SteadyAllocation Result, int Runs) Of(params (double Process, double Own)[] runs)
    {
        int at = 0;
        var result = SteadyAllocation.Of(Limit, () => runs[at++]);
        return (result, at);
    }

    [Fact]
    public void A_measure_within_the_limit_is_taken_once()
    {
        var (result, runs) = Of((90, 88));
        Assert.Equal((90, 1), (result.BytesPerTick, runs));
    }

    [Fact]
    public void What_another_thread_allocated_once_does_not_count()
    {
        var (result, runs) = Of((3000, 88), (90, 88));
        Assert.Equal((90, 2), (result.BytesPerTick, runs));
        Assert.Contains("3000 no processo, 88 na thread do motor", result.Seen, StringComparison.Ordinal);
    }

    [Fact]
    public void The_warm_up_of_the_engine_is_not_forgiven()
    {
        var (result, _) = Of((108, 106), (97, 96), (97, 96));
        Assert.Equal(107, result.BytesPerTick);
    }

    [Theory]
    [InlineData(120, 118)] // o motor aloca mais
    [InlineData(120, 88)] // o motor aloca mais, em outra thread
    [InlineData(20, 118)] // a conta do processo não pode ser menor que a do motor
    public void What_repeats_stays_above_the_limit(double process, double own)
    {
        var (result, runs) = Of((process, own), (process, own), (process, own));
        Assert.True(result.BytesPerTick > Limit, result.Seen);
        Assert.Equal(SteadyAllocation.Attempts, runs);
    }
}
