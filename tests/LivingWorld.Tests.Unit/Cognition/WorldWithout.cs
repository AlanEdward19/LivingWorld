using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Baselines;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>Uma regra da mente desligada tem de dar a vila de antes dela. Os hashes de <c>tests/baselines/world-without-*.json</c> saíram do código que
/// ainda não tinha a regra, e não deste: por isso ficam fora de <c>scripts/refresh-world-hashes.sh</c>, onde o teste se compararia com ele mesmo.</summary>
internal static class WorldWithout
{
    private const int DaysLived = 90;

    /// <summary>As regras na ordem em que chegaram: como se desliga, e como se tira o bloco (na vila de antes ele não existia). A vila de antes de uma
    /// regra também não tinha as que vieram depois dela.</summary>
    private static readonly (string Rule, Func<PsycheRules, PsycheRules> Off, Func<PsycheRules, PsycheRules> Strip)[] InOrder =
    [
        ("gossip", p => p with { Gossip = GossipRules.Disabled }, p => p with { Gossip = null }), // #144
        ("biases", p => p with { Biases = BiasRules.Disabled }, p => p with { Biases = null }), // #163
        ("grief-by-affection", p => p with { GriefByAffection = 0 }, p => p with { GriefByAffection = null }), // #146
        ("personality", p => p with { Personality = PersonalityRules.Disabled }, p => p with { Personality = null }), // #150
    ];

    private static string BaselinesDir => Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "baselines");

    /// <summary>90 dias da vila padrão com história, sem <paramref name="rule"/> e sem as que vieram depois.</summary>
    private static Dictionary<int, string> Hashes(string rule)
    {
        var gone = InOrder.SkipWhile(r => r.Rule != rule).ToList();
        Assert.NotEmpty(gone);
        return new[] { 1, 2, 3 }.ToDictionary(seed => seed, seed =>
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var psyche = gone.Aggregate(needs.Psyche, (p, r) => r.Off(p));
            var (world, clock) = ScenarioRunner.Create((ulong)seed, historyRules: HistoryRules.Default, needsRules: needs with { Psyche = psyche });
            clock.Run(world, DaysLived * world.Calendar.HoursPerDay);
            world.NeedsRules = world.NeedsRules with { Psyche = gone.Aggregate(world.NeedsRules.Psyche, (p, r) => r.Strip(p)) };
            return WorldSnapshot.CanonicalHash(world);
        });
    }

    public static void MatchesBefore(string rule) => BaselineFixture.AssertMatches(BaselinesDir, $"world-without-{rule}", Hashes(rule));

    /// <summary>Só com <c>LW_RECORD_WORLD_WITHOUT=1</c>, à mão. Quem mudar o mundo confere antes que a mudança também vale com a regra desligada.</summary>
    public static void RecordIfRequested(string rule)
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_WORLD_WITHOUT") == "1") BaselineFixture.Record(BaselinesDir, $"world-without-{rule}", Hashes(rule));
    }
}
