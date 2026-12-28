using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>Ideologia (#61): nasce de um acontecimento, passa por quem gosta de quem, muda os valores do adepto e acaba com o último deles.</summary>
public class IdeologyTests
{
    private static readonly IdeologyRules Sure = new() { FoundingPerYear = 1, ConversionPerYear = 1, LapsePerYear = 1 };

    private static CultureRules Rules(IdeologyRules? ideologies) => CultureRules.Medieval with { Ideologies = ideologies };

    private static (WorldState World, List<Npc> People) Village(IdeologyRules? ideologies, int people = 30, ulong seed = 1)
    {
        var world = CultureWorlds.Empty(seed, Rules(ideologies));
        var city = CultureWorlds.AddCity(world, 5, 5);
        var random = new Random((int)seed);
        var all = Enumerable.Range(0, people).Select(_ => CultureWorlds.AddPerson(world, city, 30, personality: CultureWorlds.RandomPersonality(random))).ToList();
        CultureWorlds.Years(world, 1); // a primeira virada dá os valores de cada um
        return (world, all);
    }

    private static void Year(WorldState world, IWorldEventSink? sink = null, bool outbreak = false)
    {
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        if (outbreak) ctx.LogEvent(WorldEventKind.OutbreakStarted, $"1|{world.Npcs.First().Id.Value}|{world.Cities[0].Id.Value}", "OutbreakSystem");
        new IdeologySystem().Tick(world, ctx);
        new CultureSystem().Tick(world, ctx);
        world.CurrentDate = world.CurrentDate.AddYears(1);
    }

    private static void Befriend(WorldState world, Npc a, Npc b)
    {
        foreach (var (from, to) in new[] { (a, b), (b, a) })
            world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), world.CurrentDate.TotalHours).Shift(RelationshipAxis.Affection, 80);
    }

    private static Ideology Preach(WorldState world, Npc founder, params (int Axis, int Value)[] values) => IdeologySystem.Preach(world,
        new TickContext(world, world.Rng, world.Scheduler), world.CultureRules!.Ideologies!, world.Cultures!, founder,
        new SortedDictionary<int, int>(values.ToDictionary(v => v.Axis, v => v.Value)), null);

    [Fact]
    public void Without_the_field_nothing_is_founded_and_nothing_reaches_the_snapshot()
    {
        string After(IdeologyRules? rules)
        {
            var (world, _) = Village(rules);
            for (int i = 0; i < 5; i++) Year(world, outbreak: true);
            return WorldSnapshot.Serialize(world);
        }

        string without = After(null);
        Assert.DoesNotContain("\"Ideologies\"", without);
        Assert.NotEqual(without, After(Sure)); // ligada, o mundo é outro
    }

    [Fact]
    public void One_is_born_from_what_marked_the_city_and_never_in_quiet_years()
    {
        var (quiet, _) = Village(Sure);
        for (int i = 0; i < 20; i++) Year(quiet);
        Assert.Null(quiet.Cultures!.Ideologies);

        var (world, _) = Village(Sure);
        var before = world.Npcs.ToDictionary(n => n.Id.Value, n => n.CultureValues!);
        var sink = new CultureWorlds.Sink();
        Year(world, sink, outbreak: true);

        var born = Assert.Single(world.Cultures!.Ideologies!);
        var outbreak = sink.Events.First(e => e.Kind == WorldEventKind.OutbreakStarted);
        var founded = sink.Events.First(e => e.Kind == WorldEventKind.IdeologyFounded);
        Assert.Equal(outbreak.EventId, founded.CauseEventId);
        Assert.Equal(born.Event, founded.EventId);
        Assert.Equal(Sure.MutatedAxes, born.Axes.Length);
        // o surto empurra a religiosidade para cima e a abertura para baixo, por igual: a primeira na lista dos eixos é a que muda
        int religiosity = CultureRules.Medieval.Axes.ToList().FindIndex(a => a.Id == "religiosidade");
        int at = Array.IndexOf(born.Axes, religiosity);
        Assert.True(at >= 0);
        Assert.NotEqual(before[born.Founder][religiosity], born.Values[at]);
    }

    [Fact]
    public void It_spreads_only_through_those_who_like_a_follower_and_changes_what_they_value()
    {
        var (world, people) = Village(Sure with { MutationPoints = 30 });
        for (int i = 1; i < 10; i++) Befriend(world, people[0], people[i]);
        var stranger = people[20];
        int[] before = (int[])people[5].CultureValues!.Clone();
        var ideology = Preach(world, people[0], (4, 10_000));
        var sink = new CultureWorlds.Sink();
        for (int i = 0; i < 12; i++) Year(world, sink);

        Assert.True(ideology.Followers.Count >= 8, $"{ideology.Followers.Count} adeptos");
        Assert.All(ideology.Followers, f => Assert.Contains(people.Take(10), p => p.Id.Value == f.Npc));
        Assert.All(ideology.Followers.Where(f => f.Npc != people[0].Id.Value), f => Assert.Equal(people[0].Id.Value, f.From));
        Assert.All(sink.Events.Where(e => e.Kind == WorldEventKind.IdeologyAdopted), e => Assert.Equal(ideology.Event, e.CauseEventId));
        Assert.True(people[5].CultureValues![4] > before[4] + 2000, $"{before[4]} -> {people[5].CultureValues![4]}");
        Assert.True(people[5].CultureValues![4] > stranger.CultureValues![4] + 1500);
    }

    [Fact]
    public void Almost_the_same_doctrine_is_the_same_ideology_and_another_one_is_new()
    {
        var (world, people) = Village(Sure);
        var first = Preach(world, people[0], (4, 9_000));
        Assert.Same(first, Preach(world, people[1], (4, 8_500)));
        Assert.Equal([people[0].Id.Value, people[1].Id.Value], first.Followers.Select(f => f.Npc));
        Assert.NotSame(first, Preach(world, people[2], (4, 1_000)));
        Assert.Equal(2, world.Cultures!.Ideologies!.Count);
    }

    [Fact]
    public void Who_is_alone_with_it_lets_it_go_and_without_the_last_follower_it_ends()
    {
        var (world, people) = Village(Sure);
        Befriend(world, people[0], people[1]);
        var ideology = Preach(world, people[0], (4, 9_000));
        Year(world);
        Assert.Equal(2, ideology.Followers.Count);

        people[0].Die(world.CurrentDate);
        var sink = new CultureWorlds.Sink();
        Year(world, sink);
        Assert.Empty(ideology.Followers);
        Assert.NotNull(ideology.EndedAtTick);
        Assert.Equal((2, 1), (ideology.Ever, sink.Count(WorldEventKind.IdeologyFaded)));
        for (int i = 0; i < 3; i++) Year(world, sink);
        Assert.Equal(1, sink.Count(WorldEventKind.IdeologyFaded)); // acaba uma vez só
    }

    /// <summary>O adepto decide pelo que ela prega com mais força do que quem só pensa igual; nos outros eixos, e em quem não a segue, nada muda.</summary>
    [Fact]
    public void A_follower_decides_by_what_it_preaches_harder_than_who_merely_thinks_the_same()
    {
        var (world, people) = Village(Sure);
        var model = world.CultureModel!;
        Preach(world, people[0], (4, people[0].CultureValues![4] > model.Norm[4] ? 9_000 : 1_000)); // para o lado em que já pende
        int[] own = people[0].CultureValues!, acting = CultureMechanic.ActingValuesOf(world, model, people[0]);
        Assert.Equal(model.Norm[4] + (own[4] - model.Norm[4]) * (int)Sure.Zeal, acting[4]);
        Assert.Equal(own.Where((_, i) => i != 4), acting.Where((_, i) => i != 4));
        Assert.Same(people[1].CultureValues, CultureMechanic.ActingValuesOf(world, model, people[1]));

        Year(world); // a virada mexe nos valores: a conta é refeita
        Assert.Equal(model.Norm[4] + (people[0].CultureValues![4] - model.Norm[4]) * (int)Sure.Zeal, CultureMechanic.ActingValuesOf(world, model, people[0])[4]);
    }

    /// <summary>O corpo que o jogador conduz não funda, não adere nem abandona por conta própria; o que já seguia continua.</summary>
    [Fact]
    public void The_body_of_a_player_neither_founds_nor_joins_nor_leaves_by_itself()
    {
        var (world, people) = Village(Sure);
        foreach (var npc in people) Assert.True(npc.Incarnate("p1").IsSuccess);
        for (int i = 0; i < 10; i++) Year(world, outbreak: true);
        Assert.Null(world.Cultures!.Ideologies);

        var ideology = Preach(world, people[0], (4, 9_000));
        ideology.Add(new IdeologyFollower(people[1].Id.Value, 0)); // sem nenhum adepto entre os seus, quem não é conduzido larga
        Befriend(world, people[0], people[2]);
        for (int i = 0; i < 10; i++) Year(world);
        Assert.Equal([people[0].Id.Value, people[1].Id.Value], ideology.Followers.Select(f => f.Npc).Order());

        people[1].ReleaseController();
        people[2].ReleaseController();
        for (int i = 0; i < 10; i++) Year(world);
        Assert.Equal([people[0].Id.Value, people[2].Id.Value], ideology.Followers.Select(f => f.Npc).Order());
    }

    /// <summary>O limite do <c>Zeal</c>: no extremo da faixa, em qualquer par de eixos, a fome e o sono críticos ainda vencem a doutrina.</summary>
    [Fact]
    public void No_doctrine_at_the_end_of_the_scale_keeps_a_starving_body_from_eating_or_an_exhausted_one_from_sleeping()
    {
        var (world, _) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(7);
        world.UseCultures(Rules(new IdeologyRules()));
        CultureWorlds.Years(world, 1);
        var model = world.CultureModel!;
        long now = world.CurrentDate.TotalHours;
        var person = world.Npcs.First(n => n.CultureValues is not null && !CultureSystem.IsChild(world, n) && n.Household is { } h && !world.FindHousehold(h)!.IsHomeless);
        var home = world.FindHousehold(person.Household!.Value)!;
        person.MoveTo(home.Location, now);
        home.Deposit(new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId), 100);
        home.Deposit(new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.WaterResourceId), 100);

        int axes = model.Norm.Length, asked = 0;
        foreach (bool hungry in new[] { true, false })
        {
            person.SetHunger(hungry ? 3 : 90, now);
            person.SetSleep(hungry ? 90 : 3, now);
            person.SetThirst(90, now);
            person.SetSocial(21, now); // a companhia também faz falta: é o que a doutrina do grupo puxa
            for (int pair = 0; pair < axes * axes * 4; pair++)
            {
                int a = pair / 4 / axes, b = pair / 4 % axes;
                if (a >= b) continue;
                var preached = new SortedDictionary<int, int> { [a] = pair % 2 * CultureModel.Scale, [b] = pair / 2 % 2 * CultureModel.Scale };
                var values = (int[])model.Norm.Clone();
                foreach (var (axis, value) in preached) values[axis] = value;
                person.SetCultureValues(values);
                world.Cultures!.Ideologies = null;
                Preach(world, person, (a, preached[a]), (b, preached[b]));
                Assert.Equal(10, world.CultureRules!.Ideologies!.Zeal);
                string said = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.ExplainDecision(world, person);
                Assert.True(said.Contains($"winner={(hungry ? "Eat" : "Sleep")}:", StringComparison.Ordinal), $"{a}={preached[a]} {b}={preached[b]}: {said}");
                asked++;
            }
        }
        Assert.Equal(axes * (axes - 1) * 4, asked);
    }

    /// <summary>Quem adere pensando o contrário não passa a defender o contrário com mais força.</summary>
    [Fact]
    public void Who_joins_while_still_thinking_the_opposite_decides_as_before()
    {
        var (world, people) = Village(Sure);
        var model = world.CultureModel!;
        var values = (int[])people[1].CultureValues!.Clone();
        values[4] = model.Norm[4] - 1_000;
        people[1].SetCultureValues(values);
        Preach(world, people[0], (4, 9_000)).Add(new IdeologyFollower(people[1].Id.Value, 0));
        world.Cultures!.Acting = null;
        Assert.Equal(values, CultureMechanic.ActingValuesOf(world, model, people[1]));
    }

    [Fact]
    public void Every_people_with_a_follower_gives_it_a_name_in_the_hour()
    {
        var (world, people) = Village(Sure);
        world.UseEmergentNames(new(), null);
        var other = CultureWorlds.AddPerson(world, world.Cities[0], 30, culture: 2);
        CultureWorlds.Years(world, 1);
        Befriend(world, people[0], other);
        var ideology = Preach(world, people[0], (4, 9_000));
        Assert.NotNull(world.Denominations!.Find(Denominating.OfIdeology(ideology.Id), 1));
        Assert.Null(world.Denominations.Find(Denominating.OfIdeology(ideology.Id), 2));
        for (int i = 0; i < 10 && ideology.Followers.Count < 2; i++) Year(world);
        Assert.NotNull(world.Denominations.Find(Denominating.OfIdeology(ideology.Id), 2));
    }

    [Fact]
    public void It_survives_the_snapshot_and_goes_on_the_same()
    {
        var (world, people) = Village(Sure);
        for (int i = 1; i < 10; i++) Befriend(world, people[0], people[i]);
        Year(world, outbreak: true);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.Serialize(world), WorldSnapshot.Serialize(back));
        for (int i = 0; i < 5; i++) { Year(world, outbreak: true); Year(back, outbreak: true); }
        Assert.Equal(WorldSnapshot.Serialize(world), WorldSnapshot.Serialize(back));
        Assert.NotEmpty(world.Cultures!.Ideologies!);
    }

    [Theory]
    [InlineData("""{"CultureValues": {"Ideologies": {"ConversionPerYear": 2}}}""", "CultureValues.Ideologies.ConversionPerYear")]
    [InlineData("""{"CultureValues": {"Ideologies": {"MutatedAxes": 12}}}""", "CultureValues.Ideologies.MutatedAxes")]
    [InlineData("""{"CultureValues": {"Ideologies": {"Dogma": 1}}}""", "Dogma")]
    public void The_scenario_refuses_what_it_does_not_know_naming_the_field(string json, string field)
    {
        var read = CultureScenarioBlock.Read(json);
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }

    [Fact]
    public void The_scenario_turns_it_on_with_an_empty_block() =>
        Assert.NotNull(CultureScenarioBlock.Read("""{"CultureValues": {"Ideologies": {}}}""").Value!.Rules!.Ideologies);
}
