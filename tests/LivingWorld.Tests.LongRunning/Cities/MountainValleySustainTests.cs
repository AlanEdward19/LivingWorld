namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#308: morar na serra não pode custar comida: em dez anos a vila do vale se mantém, como os mundos do menu
/// (<see cref="MenuWorldsSustainTests"/>), e a soma das sementes não passa mais fome do que o mesmo cenário sem relevo. O quadro de mais
/// sementes e anos é o <see cref="MountainValleyReport"/>.</summary>
[Trait("Category", "Scenario")]
public class MountainValleySustainTests
{
    [Fact]
    public void The_mountain_village_starves_no_more_than_the_same_village_on_flat_ground()
    {
        ulong[] seeds = [9, 1, 2];
        var runs = seeds.SelectMany(seed => new[] { (seed, relief: true), (seed, relief: false) }).AsParallel().AsOrdered()
            .Select(r => (r.seed, r.relief, outcome: MountainValley.Live(r.seed, r.relief, MenuWorldsSustainTests.Years))).ToList();
        string table = string.Join("\n", runs.Select(r => $"seed {r.seed} relevo={r.relief}: {r.outcome}"));
        foreach (var (_, relief, outcome) in runs)
        {
            if (!relief) continue;
            Assert.True(outcome.End >= outcome.Start * MenuWorldsSustainTests.PopulationFloor, table);
            Assert.True(outcome.StarvedPerThousand <= MenuWorldsSustainTests.StarvationCeilingPerThousand, table);
            Assert.True(outcome.Dehydrated == 0, table);
        }
        Assert.True(runs.Where(r => r.relief).Sum(r => r.outcome.Starved) <= runs.Where(r => !r.relief).Sum(r => r.outcome.Starved), table);
    }
}
