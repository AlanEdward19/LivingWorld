using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>Issue #143: a conta de cada métrica numa entrada de resposta conhecida, sem mundo.</summary>
public class LivelinessTallyTests
{
    private static readonly int Actions = Enum.GetValues<ActionType>().Length;

    private static byte[] Hours(Func<int, ActionType> actionAt) => Enumerable.Range(0, 24).Select(h => (byte)(1 + (int)actionAt(h))).ToArray();

    private static byte[] HalfAndHalf() => Hours(h => h < 12 ? ActionType.Sleep : ActionType.Work);

    private static IReadOnlyDictionary<string, double> Of(Action<LivelinessTally> feed)
    {
        var tally = new LivelinessTally(Actions, 24);
        feed(tally);
        return tally.Compute();
    }

    [Fact]
    public void A_day_split_in_two_equal_halves_has_one_bit_of_entropy()
    {
        var m = Of(t => t.AddDay(0, [new PersonDay(1, 1, HalfAndHalf())]));
        Assert.Equal(1.0, m["day_entropy"], 12);
        Assert.Equal(0.5, m["time_sleep"], 12);
        Assert.Equal(0.5, m["time_work"], 12);
    }

    [Fact]
    public void Day_distance_compares_the_same_person_with_yesterday_and_with_the_week_before()
    {
        // Dia 0 e dia 7 iguais; o dia 6 difere do 7 em 6 das 24 horas.
        var m = Of(t =>
        {
            t.AddDay(0, [new PersonDay(1, 1, HalfAndHalf())]);
            t.AddDay(6, [new PersonDay(1, 1, Hours(h => h < 6 ? ActionType.Sleep : ActionType.Work))]);
            t.AddDay(7, [new PersonDay(1, 1, HalfAndHalf())]);
        });
        Assert.Equal(6 / 24.0, m["day_distance_1"], 12);
        Assert.Equal(0, m["day_distance_7"], 12);
    }

    [Fact]
    public void Days_that_are_not_neighbours_are_never_compared()
    {
        var m = Of(t =>
        {
            t.AddDay(0, [new PersonDay(1, 1, HalfAndHalf())]);
            t.AddDay(90, [new PersonDay(1, 1, Hours(_ => ActionType.Idle))]);
        });
        Assert.Equal(0, m["day_distance_1"]);
        Assert.Equal(0, m["day_distance_7"]);
    }

    [Fact]
    public void Peers_are_only_compared_inside_the_same_craft_and_life_stage()
    {
        var sleeper = Hours(_ => ActionType.Sleep);
        Assert.Equal(0.5, Of(t => t.AddDay(0, [new PersonDay(1, 1, HalfAndHalf()), new PersonDay(2, 1, sleeper)]))["peer_distance"], 12);
        Assert.Equal(0, Of(t => t.AddDay(0, [new PersonDay(1, 1, HalfAndHalf()), new PersonDay(2, 2, sleeper)]))["peer_distance"]);
    }

    [Fact]
    public void Sync_peak_is_the_largest_share_of_people_switching_at_the_same_hour()
    {
        // Três trocam às 12 h, uma às 5 h: o pico do dia é 3 de 4.
        var m = Of(t => t.AddDay(0, [
            new PersonDay(1, 1, HalfAndHalf()), new PersonDay(2, 1, HalfAndHalf()), new PersonDay(3, 1, HalfAndHalf()),
            new PersonDay(4, 1, Hours(h => h < 5 ? ActionType.Sleep : ActionType.Work))]));
        Assert.Equal(0.75, m["sync_peak"], 12);
    }

    [Fact]
    public void Life_events_are_counted_per_person_decade()
    {
        var m = Of(t =>
        {
            t.AddPersonYears(20);
            t.AddMark(LifeMark.Marriage);
            t.AddMark(LifeMark.Marriage);
            t.AddMark(LifeMark.CrimeSuffered);
        });
        Assert.Equal(1.0, m["life_marriage"], 12);
        Assert.Equal(0.5, m["life_crime_suffered"], 12);
        Assert.Equal(1.5, m["life_events"], 12);
    }

    [Fact]
    public void Lives_differ_by_the_share_of_years_and_states_that_are_not_the_same()
    {
        // Dois anos × duas dimensões; só o ofício do segundo ano difere: 1 de 4.
        IReadOnlyList<LifeYear> a = [new(1, [3, 0]), new(1, [3, 0])], b = [new(2, [3, 0]), new(2, [5, 0])];
        Assert.Equal(0.25, Of(t => t.AddLives([a, b]))["life_diversity"], 12);
    }

    [Fact]
    public void Bonds_and_isolation_are_shares_of_the_people_sampled()
    {
        var m = Of(t => { t.AddNetwork(4, 1); t.AddNetwork(0, 0); });
        Assert.Equal(2, m["bonds"], 12);
        Assert.Equal(0.5, m["bonds_outside"], 12);
        Assert.Equal(0.5, m["isolated"], 12);
    }

    [Fact]
    public void An_urgent_decision_splits_its_motive_by_the_size_of_each_term_of_the_winner()
    {
        var m = Of(t => new DecisionProbe(t).Urgent(
            [
                new UtilityContribution(ActionType.Eat, UtilityTerm.Hunger, 60),
                new UtilityContribution(ActionType.Eat, UtilityTerm.Grief, -20),
                new UtilityContribution(ActionType.Work, UtilityTerm.IncomeNeed, 500), // perdeu: não é motivo
            ], ActionType.Eat, ActionType.Eat));
        Assert.Equal(0.75, m["motive_urgency"], 12);
        Assert.Equal(0.25, m["motive_emotion"], 12);
        Assert.Equal(0, m["motive_planning"]);
    }

    [Fact]
    public void A_choice_replaced_by_the_body_counts_as_urgency()
    {
        var m = Of(t => new DecisionProbe(t).Urgent([new UtilityContribution(ActionType.Socialize, UtilityTerm.StrongBond, 40)], ActionType.Socialize, ActionType.Travel));
        Assert.Equal(1, m["motive_urgency"], 12);
    }

    [Theory]
    [InlineData(ActionType.Work, ActionType.Work, false, false, "motive_routine")]
    [InlineData(ActionType.Buy, ActionType.Buy, false, false, "motive_planning")]
    [InlineData(ActionType.Work, ActionType.Idle, false, false, "motive_emotion")]
    [InlineData(ActionType.Work, ActionType.Idle, true, false, "motive_self")] // cólica: o corpo, não o humor
    [InlineData(ActionType.Work, ActionType.Work, false, true, "motive_self")]
    public void A_calm_decision_takes_the_motive_of_what_changed_the_routine(ActionType routine, ActionType mood, bool byBody, bool byBrain, string motive) =>
        Assert.Equal(1, Of(t => new DecisionProbe(t).Calm(routine, mood, byBody, byBrain))[motive], 12);

    [Fact]
    public void Every_utility_term_has_a_motive() =>
        Assert.All(Enum.GetValues<UtilityTerm>(), term => Assert.True(Enum.IsDefined(DecisionProbe.MotiveOf(term))));

    /// <summary>Irmão, filho e quem divide a casa não são laço de fora; conhecido sem nada em comum é.</summary>
    [Fact]
    public void Family_and_housemates_are_not_bonds_outside()
    {
        var people = ScenarioRunner.Create(1).World.Npcs;
        var (a, b) = people.SelectMany(x => people.Select(y => (x, y))).First(p => p.x.Id.Value < p.y.Id.Value
            && p.x is { MotherId: null, FatherId: null } && p.y is { MotherId: null, FatherId: null } && LivelinessObserver.IsOutside(p.x, p.y));
        var child = people.First(n => n is { MotherId: null, FatherId: null } && n != a && n != b && LivelinessObserver.IsOutside(n, b));

        child.RecordParents(b.Id, null);
        Assert.False(LivelinessObserver.IsOutside(child, b) || LivelinessObserver.IsOutside(b, child));
        Assert.True(LivelinessObserver.IsOutside(a, b));
        a.RecordParents(new NpcId(9_001), null);
        b.RecordParents(new NpcId(9_001), null);
        Assert.False(LivelinessObserver.IsOutside(a, b));

        var (c, d) = (people.First(n => n.Household is not null), people.First(n => LivelinessObserver.IsOutside(n, people.First(m => m.Household is not null))));
        d.JoinHousehold(c.Household!.Value);
        Assert.False(LivelinessObserver.IsOutside(c, d));
    }

    /// <summary>O lado do pai conta como o da mãe, e quem é casado não é laço de fora mesmo em casas separadas.</summary>
    [Theory]
    [InlineData("pai")]
    [InlineData("irmão só de pai")]
    [InlineData("cônjuge")]
    public void The_fathers_side_and_the_spouse_are_family_too(string tie)
    {
        var people = ScenarioRunner.Create(1).World.Npcs;
        var (a, b) = people.SelectMany(x => people.Select(y => (x, y))).First(p => p.x != p.y && p.x.Spouse is null && p.y.Spouse is null
            && p.x is { MotherId: null, FatherId: null } && p.y is { MotherId: null, FatherId: null } && LivelinessObserver.IsOutside(p.x, p.y));
        if (tie == "pai") a.RecordParents(new NpcId(9_001), b.Id);
        else if (tie == "cônjuge") { a.Marry(b.Id); b.Marry(a.Id); }
        else { a.RecordParents(new NpcId(9_001), new NpcId(9_003)); b.RecordParents(new NpcId(9_002), new NpcId(9_003)); }
        Assert.False(LivelinessObserver.IsOutside(a, b));
        Assert.False(LivelinessObserver.IsOutside(b, a));
    }

    [Fact]
    public void Band_is_the_median_and_the_extremes_of_the_seeds()
    {
        static SeedRun Run(ulong seed, double x) => new(seed, [], new Dictionary<string, double> { ["x"] = x });
        var band = LivelinessBand.Of([Run(4, 2), Run(2, 1), Run(3, 4), Run(1, 9)])["x"];
        Assert.Equal((3, 1, 9), (band.Median, band.Min, band.Max));
        Assert.Equal([9, 1, 4, 2], band.BySeed); // na ordem das sementes, não na de chegada
        Assert.True(band.Contains(1) && band.Contains(9));
        Assert.False(band.Contains(0.99) || band.Contains(9.01));
    }
}
