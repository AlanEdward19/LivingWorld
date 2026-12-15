using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#488 (AD-354): na vila de código quem chegava ao fim do passeio curto com alguém ao alcance ficava com a companhia, e se ela ia embora só percebia no despertar seguinte (até 3 h
/// sozinha). O olhar de novo de hora em hora (#353) custava despertares sem efeito (AD-350). Agora a partida é o evento: quem sai deixa só quem esperava ali com ela como a única companhia, a
/// espera começa na partida e o despertar dele vem na hora da desistência. Controle: <c>LW_AD192=noleftalone</c> (<c>StreetRules.CompanyLeavingWakes</c> desligado), o de antes.</summary>
public class OutingCompanyLoss488Tests(ITestOutputHelper output)
{
    private static readonly Personality Neutral = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private static CityLayoutRules? Layout(bool rule) =>
        rule ? null : CityLayoutRules.Default with { Streets = CityLayoutRules.Default.Streets with { CompanyLeavingWakes = false } };

    private static Npc Adult(WorldState world, long id, CellCoord home, CellCoord at, City city)
    {
        var npc = new Npc(new NpcId(id), "p" + id + " Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, home,
            motherId: null, fatherId: null, household: null, health: 100, personality: Neutral, profession: ProfessionType.None, currentLocation: home, city: city.Id);
        world.AddNpc(npc);
        var house = new Household(new HouseholdId(id), home, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(house);
        npc.JoinHousehold(house.Id);
        npc.MoveTo(at, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        return npc;
    }

    /// <summary>Ela chegou ao fim do passeio (5 células a leste de casa, longe do largo e de conhecidos) e achou ali a vizinha (e, com <paramref name="third"/>, mais alguém); o despertar dela
    /// está marcado para daqui a 5 h. A vizinha sai para casa.</summary>
    private static (WorldState World, Npc Her) Neighbour(bool rule, bool third)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, cityLayout: Layout(rule)).World;
        world.CurrentDate = world.CurrentDate.AddHours((15 - world.CurrentDate.Hour + 24) % 24);
        var city = world.ActiveCities().First();
        var home = new CellCoord(city.Location.X, city.Location.Y + 6);
        var stroll = new CellCoord(home.X + 5, home.Y);
        var her = Adult(world, 1, home, stroll, city);
        her.SetIntent(ActionType.Socialize, world.CurrentDate.TotalHours, stroll.X.ToString(CultureInfo.InvariantCulture) + "," + stroll.Y.ToString(CultureInfo.InvariantCulture));
        var neighbourHome = new CellCoord(home.X + 12, home.Y);
        var neighbour = Adult(world, 2, neighbourHome, stroll, city);
        if (third) Adult(world, 3, new CellCoord(home.X - 6, home.Y), stroll, city);
        long now = world.CurrentDate.TotalMilliseconds;
        var markets = MarketIndex.BuildForTick(world);
        Assert.False(SocialOuting.IsGatheringPlace(world, her, stroll, markets));
        Assert.False(SocialOuting.Look(world, her, now, markets)); // viu gente no fim do passeio: sem o olhar de novo por hora (AD-350)
        world.ReplaceNpcWake(her.Id.Value, world.CurrentDate.TotalHours + 5);
        SocialOuting.Left(world, neighbour, neighbourHome, now, markets);
        neighbour.MoveTo(neighbourHome, world.CurrentDate.TotalHours); // foi embora
        return (world, her);
    }

    [Fact]
    public void When_her_only_company_leaves_the_end_of_the_stroll_her_wait_alone_starts_then_and_she_wakes_at_the_give_up()
    {
        var (world, her) = Neighbour(rule: true, third: false);
        long hour = world.CurrentDate.TotalHours;
        Assert.Equal(world.CurrentDate.TotalMilliseconds, world.Careers?.OutingsSeen?.Single().AloneSinceMs);
        Assert.Equal(hour + 1, world.PendingWakeTickOf(her.Id.Value)); // a desistência (20 min) na hora cheia seguinte, não 5 h depois
        Assert.True(SocialOuting.Look(world, her, world.CurrentDate.TotalMilliseconds + WorldMillis.PerHour, MarketIndex.BuildForTick(world)) is false && SocialOuting.GaveUpHere(world, her));
    }

    [Fact]
    public void Whoever_still_has_someone_in_reach_is_not_left_alone()
    {
        var (world, her) = Neighbour(rule: true, third: true);
        Assert.Null(world.Careers?.OutingsSeen);
        Assert.Equal(world.CurrentDate.TotalHours + 5, world.PendingWakeTickOf(her.Id.Value));
    }

    [Fact]
    public void Without_the_rule_she_only_notices_at_her_next_wake_as_before()
    {
        var (world, her) = Neighbour(rule: false, third: false);
        Assert.Null(world.Careers?.OutingsSeen);
        Assert.Equal(world.CurrentDate.TotalHours + 5, world.PendingWakeTickOf(her.Id.Value));
    }

    internal static StrollGiveUp441Tests.Wait Measure(ulong seed, bool rule, int days) => StrollGiveUp441Tests.Measure(seed, days, Layout(rule));

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_code_village_whoever_loses_company_at_the_end_of_the_stroll_waits_alone_at_most_two_hours()
    {
        var seeds = new[] { 1UL, 2UL, 3UL };
        var rows = seeds.Select(seed => (Seed: seed, Now: Measure(seed, rule: true, days: 10), Before: Measure(seed, rule: false, days: 10))).ToList();
        string table = string.Join("; ", rows.Select(r => $"{r.Seed}: sozinho {r.Before.AloneHours:F0} -> {r.Now.AloneHours:F0} h (maior espera {r.Before.LongestAloneHours} -> {r.Now.LongestAloneHours} h)"));
        output.WriteLine(table);
        Assert.True(rows.Any(r => r.Before.LongestAloneHours >= 3), table); // o achado: perceber só no despertar seguinte
        foreach (var r in rows)
            Assert.True(r.Now.LongestAloneHours <= 2, table);
        Assert.True(rows.Sum(r => r.Now.AloneHours) < rows.Sum(r => r.Before.AloneHours), table);
    }
}
