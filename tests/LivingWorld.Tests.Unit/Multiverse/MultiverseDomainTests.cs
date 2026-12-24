using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#690, ADR-0068: seed por linhagem, sorteio com duas raízes e o bloco <c>Multiverse</c> do cenário.</summary>
public class MultiverseDomainTests
{
    [Fact]
    public void Seed_changes_with_parent_instant_and_intervention_and_never_with_the_process()
    {
        ulong seed = UniverseSeed.Branch(1, 3_600_000, "admin-1");
        Assert.Equal(13325879849887815159UL, seed);
        Assert.NotEqual(seed, UniverseSeed.Branch(2, 3_600_000, "admin-1"));
        Assert.NotEqual(seed, UniverseSeed.Branch(1, 7_200_000, "admin-1"));
        Assert.NotEqual(seed, UniverseSeed.Branch(1, 3_600_000, "admin-2"));
    }

    [Fact]
    public void Lines_share_history_until_the_first_fork_that_separates_them()
    {
        var a = UniverseLineage.ChildOf(null, 1, 100, "a", 10);
        var b = UniverseLineage.ChildOf(null, 1, 300, "b", 20);
        var aa = UniverseLineage.ChildOf(a, 10, 250, "aa", 11);
        Assert.Equal(100, UniverseLineage.SharedUntilMs(1, null, 10, a));
        Assert.Equal(100, UniverseLineage.SharedUntilMs(10, a, 20, b));
        Assert.Equal(250, UniverseLineage.SharedUntilMs(10, a, 11, aa));
        Assert.Equal(100, UniverseLineage.SharedUntilMs(1, null, 11, aa));
        Assert.Equal(long.MaxValue, UniverseLineage.SharedUntilMs(10, a, 10, a));
        Assert.Null(UniverseLineage.SharedUntilMs(2, null, 10, a));
    }

    [Theory]
    [InlineData("mortality", true)]
    [InlineData("conception", true)]
    [InlineData("weather-hour", true)]
    [InlineData("combat-round-1-a-2", true)]
    [InlineData("multiverse", true)]
    [InlineData("weather-regime", false)]
    [InlineData("disease-founder-immunity", false)]
    [InlineData("genome", false)]
    [InlineData("name", false)]
    public void Luck_is_drawn_again_on_a_branch_and_the_person_is_not(string purpose, bool drawnAgain)
    {
        var origin = new WorldRngRegistry(7);
        var branch = new WorldRngRegistry(7, 99, origin.Snapshot());
        Assert.Equal(drawnAgain, origin.OneShot(purpose + (purpose.Contains('-') ? "" : "-1")).NextDouble() != branch.OneShot(purpose + (purpose.Contains('-') ? "" : "-1")).NextDouble());
        Assert.Equal(drawnAgain, origin.StreamFor(purpose, 5).NextDouble() != branch.StreamFor(purpose, 5).NextDouble());
    }

    [Fact]
    public void Block_absent_or_disabled_is_off_and_empty_block_uses_defaults()
    {
        Assert.Null(MultiverseScenarioBlock.Read("{}").Value);
        Assert.Null(MultiverseScenarioBlock.Read("""{"Multiverse":{"Enabled":false,"MaxUniverses":3}}""").Value);
        Assert.Equal(new MultiverseRules().MaxUniverses, MultiverseScenarioBlock.Read("""{"Multiverse":{}}""").Value!.MaxUniverses);
        var read = MultiverseScenarioBlock.Read("""{"Multiverse":{"MaxUniverses":3,"Travel":{"Injury":5},"Artifacts":[{"ResourceId":4,"Consumed":true}]}}""").Value!;
        Assert.Equal((3, 5, true), (read.MaxUniverses, read.Travel.Injury, read.Artifacts[0].Consumed));
    }

    [Theory]
    [InlineData("""{"Multiverse":[]}""", "Multiverse: objeto")]
    [InlineData("""{"Multiverse":{"Enabled":1}}""", "Multiverse.Enabled")]
    [InlineData("""{"Multiverse":{"MaxUniverses":0}}""", "Multiverse.MaxUniverses")]
    [InlineData("""{"Multiverse":{"MaxMegabytes":0}}""", "Multiverse.MaxMegabytes")]
    [InlineData("""{"Multiverse":{"Instants":null}}""", "Multiverse.Instants")]
    [InlineData("""{"Multiverse":{"Instants":{"DailyDays":0}}}""", "Multiverse.Instants.DailyDays")]
    [InlineData("""{"Multiverse":{"Instants":{"MonthlyYears":-1}}}""", "Multiverse.Instants.MonthlyYears")]
    [InlineData("""{"Multiverse":{"CatchUpMaxDays":0}}""", "Multiverse.CatchUpMaxDays")]
    [InlineData("""{"Multiverse":{"Travel":{"Injury":101}}}""", "Multiverse.Travel.Injury")]
    [InlineData("""{"Multiverse":{"Artifacts":[{"ResourceId":0}]}}""", "Multiverse.Artifacts[0].ResourceId")]
    [InlineData("""{"Multiverse":{"Artifacts":[{"ResourceId":1,"Jump":false,"Cross":false}]}}""", "Multiverse.Artifacts[0]")]
    [InlineData("""{"Multiverse":{"MaxUniverse":2}}""", "MaxUniverse")]
    [InlineData("""{"Multiverse":{"Words":{"Skills":null}}}""", "Multiverse.Words.Skills")]
    [InlineData("""{"Multiverse":{"Words":{"Resources":[{"Id":0,"Key":"ferro"}]}}}""", "Multiverse.Words.Resources[0].Id")]
    [InlineData("""{"Multiverse":{"Words":{"Skills":[{"Id":1,"Key":"a"},{"Id":1,"Key":"b"}]}}}""", "Multiverse.Words.Skills[1].Id")]
    [InlineData("""{"Multiverse":{"Words":{"Skills":[{"Id":1,"Key":" "}]}}}""", "Multiverse.Words.Skills[0].Key")]
    [InlineData("""{"Multiverse":{"Words":{"Skills":[{"Id":1,"Key":"a"},{"Id":2,"Key":"a"}]}}}""", "Multiverse.Words.Skills[1].Key")]
    [InlineData("""{"Multiverse":{"Words":{"Professions":[{"Id":1,"Key":"a","Nearest":["b"]},{"Id":2,"Key":"b"}]}}}""", "Multiverse.Words.Professions[0].Nearest[0]")]
    public void Bad_block_is_refused_with_the_field_name(string json, string field)
    {
        var read = MultiverseScenarioBlock.Read(json);
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }

    /// <summary>O instante a que o poder mira existe em qualquer mundo: a grade nunca o poda, e ele nunca passa do pedido.</summary>
    [Fact]
    public void Aimed_instant_is_always_one_the_grid_keeps()
    {
        var calendar = new WorldCalendar(24, 30, 12);
        var rules = new InstantRules { DailyDays = 3, MonthlyYears = 2 };
        long month = calendar.HoursPerMonth, year = calendar.HoursPerYear, now = 5 * year + 7 * month + 100;
        for (long tick = 0; tick <= now; tick += 113)
        {
            long aim = InstantGrid.Aim(calendar, rules, tick, now, divergeTick: 0);
            Assert.True(aim <= tick && InstantGrid.IsMonthTurn(calendar, aim));
            Assert.True(InstantGrid.Keeps(calendar, rules, aim, now), $"{tick} → {aim}");
        }
        Assert.Equal(5 * year + 6 * month, InstantGrid.Aim(calendar, rules, now - month, now, 0));
        Assert.Equal(2 * year, InstantGrid.Aim(calendar, rules, 2 * year + 3 * month + 5, now, 0)); // velho: só a virada de ano sobrou
        Assert.Equal(5 * year, InstantGrid.Aim(calendar, rules, now - month, now, 5 * year + 6 * month)); // antes da separação: a grade da mãe é a dela
        Assert.False(InstantGrid.Keeps(calendar, rules, now - 4 * calendar.HoursPerDay - 1, now));
    }

    /// <summary>#217: a cópia que uma linha fez dele morre e volta por si: a viagem do original não muda, nem quando é ele que morre depois.</summary>
    [Fact]
    public void The_copy_that_dies_and_comes_back_keeps_its_own_journey()
    {
        var (home, line) = (Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var registry = new MultiverseRegistry(home, home);
        registry.Add(home, null, UniverseKind.Foreign, "casa", 1, 1, 0, 100);
        registry.Add(line, home, UniverseKind.Branch, "linha", 2, 1, 50, 80);
        var person = new NpcId(7);
        var original = new OpenCrossing("a", home, person, line);
        var copy = new OpenCrossing("b", home, person, line, SplitAt: 9);
        registry.Open(original);
        registry.Open(copy);

        registry.Died(copy, "Ana", 60);
        Assert.Equal([original], registry.Crossings);
        var lost = Assert.Single(registry.Lost);
        Assert.Equal(9UL, lost.SplitAt);
        registry.CameBack(lost, copy.Id, "Ana", 70);

        Assert.Empty(registry.Lost);
        Assert.Equal([original, copy], registry.Crossings);
        Assert.Equal([("died", 60L), ("returned", 70L)], registry.Journal.Select(e => (e.Kind, e.AtMs[0])));

        registry.Died(copy, "Ana", 75);
        registry.Open(original with { Id = "c" }); // o original segue viajando: a cópia continua morta
        Assert.Equal(9UL, Assert.Single(registry.Lost).SplitAt);
    }
}
