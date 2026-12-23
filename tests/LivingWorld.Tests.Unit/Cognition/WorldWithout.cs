using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Baselines;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>Uma regra da mente desligada tem de dar a vila de antes dela. Os hashes de <c>tests/baselines/world-without-*.json</c> foram
/// conferidos com o código que ainda não tinha a regra; quando o mundo muda por outro motivo, <c>scripts/refresh-world-hashes.sh</c> regrava.</summary>
internal static class WorldWithout
{
    private const int DaysLived = 90;

    private static string BaselinesDir => Path.Combine(LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot(), "tests", "baselines");

    /// <summary>90 dias da vila padrão com história e a regra desligada por <paramref name="off"/>. <paramref name="strip"/> tira o bloco da
    /// regra antes do hash: na vila de antes ele não existia.</summary>
    private static Dictionary<int, string> Hashes(Func<PsycheRules, PsycheRules> off, Func<PsycheRules, PsycheRules> strip) =>
        new[] { 1, 2, 3 }.ToDictionary(seed => seed, seed =>
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create((ulong)seed, historyRules: HistoryRules.Default, needsRules: needs with { Psyche = off(needs.Psyche) });
            clock.Run(world, DaysLived * world.Calendar.HoursPerDay);
            world.NeedsRules = world.NeedsRules with { Psyche = strip(world.NeedsRules.Psyche) };
            return WorldSnapshot.CanonicalHash(world);
        });

    public static void MatchesBefore(string rule, Func<PsycheRules, PsycheRules> off, Func<PsycheRules, PsycheRules> strip) =>
        BaselineFixture.AssertMatches(BaselinesDir, $"world-without-{rule}", Hashes(off, strip));

    /// <summary>Só com <c>LW_RECORD_WORLD_WITHOUT=1</c>.</summary>
    public static void RecordIfRequested(string rule, Func<PsycheRules, PsycheRules> off, Func<PsycheRules, PsycheRules> strip)
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_WORLD_WITHOUT") == "1") BaselineFixture.Record(BaselinesDir, $"world-without-{rule}", Hashes(off, strip));
    }
}
