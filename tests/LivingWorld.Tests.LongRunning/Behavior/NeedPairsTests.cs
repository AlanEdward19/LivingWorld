using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Behavior;

/// <summary>#147: cada necessidade nova muda o que a pessoa faz: a mesma vila do menu, na mesma seed, com e sem ela (30 dias depois de 20 de aquecimento).
/// Uma necessidade que ninguém lê reprova o seu par.</summary>
[Trait("Category", "Scenario")]
public class NeedPairsTests
{
    private const int Seeds = 20, Wins = 18, Days = 30;
    private const string Town = "cidade-media";

    private static void Pair(Action<JsonObject> without, Func<NeedsProbe, double> metric, bool rises)
    {
        var results = new (double Off, double On)[Seeds];
        Parallel.For(0, Seeds * 2, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            double value = metric(NeedsProbe.Run(Town, (ulong)(i / 2 + 1), Days, i % 2 == 0 ? without : null));
            if (i % 2 == 0) results[i / 2].Off = value; else results[i / 2].On = value;
        });
        int hits = results.Count(r => rises ? r.On > r.Off : r.On < r.Off);
        Assert.True(hits >= Wins, $"{hits}/{Seeds}: " + string.Join(" ", results.Select(r => $"{r.Off:F3}→{r.On:F3}")));
    }

    [Fact]
    public void The_day_is_more_varied_with_the_catalog() => Pair(NeedsProbe.Without(), p => p.Entropy, rises: true);

    [Fact]
    public void Less_of_the_free_time_is_idle_at_home_without_a_reason() => Pair(NeedsProbe.Without(), p => p.IdleWithoutReason / p.FreeHours, rises: false);

    [Fact]
    public void Who_misses_their_own_talks_more() => Pair(NeedsProbe.Without("belonging"), p => p.PerDay(p.SocialHours), rises: true);

    [Fact]
    public void Who_lacks_esteem_shows_up_at_the_square() => Pair(NeedsProbe.Without("esteem"), p => p.PerDay(p.SquareHours), rises: true);

    [Fact]
    public void Who_lacks_purpose_leaves_the_house() => Pair(NeedsProbe.Without("purpose"), p => p.PerDay(p.HomeFreeHours), rises: false);

    [Fact]
    public void A_tired_body_rests_after_the_shift() => Pair(NeedsProbe.Without("rest"), p => p.AfterWorkIdle / p.AfterWork, rises: true);

    [Fact]
    public void Who_lacks_leisure_goes_out() => Pair(NeedsProbe.Without("leisure"), p => p.PerDay(p.HomeFreeHours), rises: false);

    /// <summary>O exemplo da issue: a mesma vila sem o largo como lugar de lazer (nada mais muda) é mais sozinha.</summary>
    [Fact]
    public void A_village_with_a_square_is_less_lonely() => Pair(WithoutSquare, p => p.Loneliness, rises: false);

    private static void WithoutSquare(JsonObject root)
    {
        foreach (var need in root[DefaultNeeds.Block]!["Needs"]!.AsArray())
        {
            var sources = need!["SatisfiedBy"]!.AsArray();
            for (int i = sources.Count - 1; i >= 0; i--)
                if (sources[i]!["Place"]?.ToString() == "Square") sources.RemoveAt(i);
            if (need["Places"] is JsonObject places) places.Remove("Square");
        }
    }

    /// <summary>Um adulto em cada três da vila é furtado por um vizinho: com a necessidade de segurança, as vítimas passam mais do tempo livre em casa.</summary>
    [Fact]
    public void Who_was_robbed_stays_closer_to_home()
    {
        var results = new (double Off, double On)[Seeds];
        Parallel.For(0, Seeds * 2, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            double value = HomeShareOfVictims((ulong)(i / 2 + 1), i % 2 == 0 ? NeedsProbe.Without("safety") : null);
            if (i % 2 == 0) results[i / 2].Off = value; else results[i / 2].On = value;
        });
        int hits = results.Count(r => r.On > r.Off);
        Assert.True(hits >= Wins, $"{hits}/{Seeds}: " + string.Join(" ", results.Select(r => $"{r.Off:F3}→{r.On:F3}")));
    }

    private static double HomeShareOfVictims(ulong seed, Action<JsonObject>? edit)
    {
        var (world, clock) = MenuWorlds.Load(Town, seed, edit);
        clock.Run(world, 20 * world.Calendar.HoursPerDay);
        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 16).OrderBy(n => n.Id.Value).ToList();
        var victims = new HashSet<long>();
        for (int i = 0; i + 1 < adults.Count; i += 3)
        {
            PsycheMechanic.Experience(world, adults[i], LifeEventKind.Robbed, adults[i + 1].Id.Value, world.CurrentDate.TotalHours);
            victims.Add(adults[i].Id.Value);
        }
        return NeedsProbe.Measure(world, clock, 20, npc => victims.Contains(npc.Id.Value)) is var probe ? probe.HomeFreeHours / probe.FreeHours : 0;
    }
}
