using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Baselines;
using LivingWorld.Tests.Unit.Population;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#144: o que a conversa com alguém de verdade faz pelos vínculos da vila, e o que o assunto dela faz pelo mundo.</summary>
public class ConversationTiesTests
{
    private static readonly Lazy<TieWatch.Ties[]> WithoutPartner = new(() => ParallelSeeds.Map(1, DefaultVillageDecade.Seeds, seed =>
    {
        var ties = new TieWatch();
        var needs = ScenarioRunner.DefaultNeedsRules;
        DemographyReport.Run(seed, DefaultVillageDecade.Years, warmupYears: 0,
            needsRules: needs with { Psyche = needs.Psyche with { Gossip = GossipRules.Default with { TalkWithoutPartner = true } } },
            afterMonth: (world, month) =>
            {
                ties.AfterMonth(world);
                if (month + 1 == DefaultVillageDecade.Years * world.Calendar.MonthsPerYear) ties.Close(world);
            });
        return ties.Final!;
    }));

    /// <summary>10 anos, 20 sementes: os vínculos por adulto e a parte deles entre quem nunca dividiu casa nem oficina são os gravados.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    [Trait("Baseline", "World")] // #583: conferido em todo PR (scripts/world-baselines.sh)
    public void Ties_of_the_village_are_the_recorded_ones() => BaselineFixture.AssertMatches(BaselinesDir, "conversation-ties", Measured());

    /// <summary>10 anos, 20 sementes: sem a conversa com alvo, a parte dos vínculos entre quem nunca dividiu casa nem oficina cai.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Ties_outside_home_and_work_come_from_talking()
    {
        var actual = Measured();
        int fewer = actual.Count(p => WithoutPartner.Value[p.Key - 1].OutsidePerThousand < p.Value.OutsidePerThousand);
        Assert.True(fewer >= 18, $"{fewer}/20: {string.Join(" ", actual.Select(p => $"{p.Value.OutsidePerThousand}>{WithoutPartner.Value[p.Key - 1].OutsidePerThousand}"))}");
    }

    /// <summary>Regrava só com <c>LW_RECORD_VILLAGE_DECADE=1</c> (<c>scripts/refresh-world-hashes.sh</c>).</summary>
    [Fact, Trait("Category", "Scenario")]
    public void Record_village_decade_ties_when_explicitly_requested()
    {
        if (Environment.GetEnvironmentVariable("LW_RECORD_VILLAGE_DECADE") == "1") BaselineFixture.Record(BaselinesDir, "conversation-ties", Measured());
    }

    private static Dictionary<int, TieWatch.Ties> Measured() => DefaultVillageDecade.Runs.ToDictionary(r => (int)r.Seed, r => r.Ties);

    /// <summary>Os mesmos adultos da mesma vila, com o mesmo resto, muito e pouco extrovertidos: um ano depois os extrovertidos têm mais
    /// vínculos.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_more_outgoing_end_with_more_ties()
    {
        var pairs = ParallelSeeds.Map(1, 20, seed => (High: Ties(seed, 90), Low: Ties(seed, 10)));
        int more = pairs.Count(p => p.High > p.Low);
        Assert.True(more >= 18, $"{more}/20: {string.Join(" ", pairs.Select(p => $"{p.High:F1}/{p.Low:F1}"))}");

        static double Ties(ulong seed, int extroversion)
        {
            var (world, clock) = ScenarioRunner.Create(seed);
            var cohort = world.Npcs.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and < 55).OrderBy(n => n.Id.Value).Where((_, i) => i % 3 == 0).ToList();
            foreach (var npc in cohort) npc.RewritePersonality(npc.Personality with { Extroversion = extroversion });
            clock.Run(world, world.Calendar.HoursPerYear);
            return cohort.Where(n => n.IsAlive).Average(n => TieWatch.TiesOf(world, n).Count());
        }
    }

    /// <summary>O consumidor é real: com história ligada, o que se ouve muda o que as pessoas fazem. Compara onde estão, o que têm e quem
    /// vive (nada do que guarda a própria conversa). Só pesa onde houve perigo ou fome para contar: a vila em paz vive igual.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Turning_the_topic_off_changes_the_world_in_ten_years()
    {
        const int Seeds = 12;
        var arms = ParallelSeeds.Map(1, 2 * Seeds, i => Lived((i + 1) / 2, topic: i % 2 == 0));
        int changed = Enumerable.Range(0, Seeds).Count(s => arms[2 * s] != arms[2 * s + 1]);
        Assert.True(changed >= Seeds / 4, $"{changed}/{Seeds}");

        static string Lived(ulong seed, bool topic)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(seed, historyRules: HistoryRules.Default,
                needsRules: needs with { Psyche = needs.Psyche with { Gossip = GossipRules.Default with { Topic = topic } } });
            clock.Run(world, 10 * world.Calendar.HoursPerYear);
            return string.Join(";", world.Npcs.Select(n => $"{n.Id.Value}:{n.IsAlive}:{n.CurrentLocation}:{n.Wallet.Amount}"));
        }
    }

    private static readonly string BaselinesDir = Path.Combine(RepoRoot(), "tests", "baselines");

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
