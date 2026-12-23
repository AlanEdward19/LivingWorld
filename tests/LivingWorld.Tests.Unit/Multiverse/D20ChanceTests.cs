using LivingWorld.Domain.Shared;

namespace LivingWorld.Tests.Unit.Multiverse;

public class D20ChanceTests
{
    /// <summary>#695: o risco mostrado antes de saltar é o do dado que se rola.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(18)]
    [InlineData(30)]
    public void Shown_chance_matches_what_is_rolled(int difficulty)
    {
        var profile = VarianceProfile.Dramatico("multiverse");
        var rng = new WorldRng(695);
        const int Rolls = 40_000;
        var seen = Enumerable.Range(0, Rolls).Select(_ => Resolver.Resolve(difficulty, 0, profile, rng)).CountBy(r => r).ToDictionary();
        double total = 0;
        foreach (var result in Enum.GetValues<ResolutionResult>())
        {
            double chance = Resolver.D20Chance(result, difficulty, 0, profile);
            total += chance;
            Assert.InRange(seen.GetValueOrDefault(result) / (double)Rolls, chance - 0.02, chance + 0.02);
        }
        Assert.Equal(1, total, 9);
    }
}
