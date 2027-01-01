using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Books;
using LivingWorld.Simulation.History.Towns;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#987: o que a cidade conta de si pesa em quem pensa em mudar, e só para quem alguém contou.</summary>
public class TownTalesTests
{
    private sealed record Scene(WorldState World, City Home, City Other, Household House, Npc Head, Npc Neighbour, Npc Away);

    private static Scene New(TownMemoryRules? memory, bool friends = true)
    {
        var world = new WorldState(ScenarioRunner.DefaultCalendar, seed: 17, ScenarioRunner.DefaultMap(17), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules,
            historyRules: HistoryRules.Default with { Towns = TownHistoryRules.Default with { Memory = memory } });
        City Add(int at)
        {
            var city = new City(world.NextCityId(), new CellCoord(at, at), 0, null, AggregatePopulationPool.Empty);
            world.AddCity(city);
            return city;
        }
        var (home, other) = (Add(0), Add(4));
        Npc Person(long id, City city)
        {
            var npc = new Npc(new NpcId(id), $"p{id}", Sex.Male, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, city.Location, motherId: null,
                fatherId: null, household: null, health: 80, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!,
                profession: ProfessionType.None, currentLocation: city.Location, city: city.Id);
            world.AddNpc(npc);
            return npc;
        }
        var (head, neighbour, away) = (Person(1, home), Person(2, home), Person(3, other));
        var house = new Household(new HouseholdId(1), home.Location, head.Id, [head.Id], city: home.Id);
        world.AddHousehold(house);
        if (friends)
            foreach (var friend in new[] { neighbour, away }) Befriend(world, head, friend);
        return new Scene(world, home, other, house, head, neighbour, away);
    }

    private static void Befriend(WorldState world, Npc who, Npc friend) =>
        world.GetOrCreateRelationship(new RelationshipKey(who.Id, friend.Id), 0).Shift(RelationshipAxis.Affection, 50);

    /// <summary>O fato aconteceu em <paramref name="city"/>; <paramref name="told"/>: a cidade o conta.</summary>
    private static void Happened(Scene s, City city, WorldEventKind kind, string payload, bool told, Npc? by = null, Npc? to = null)
    {
        long now = s.World.CurrentDate.TotalHours;
        var fact = new Fact(s.World.NextFactIdAndAdvance(), now, kind, by is null ? [] : to is null ? [by.Id] : [by.Id, to.Id], city.Id, 0.9, payload);
        s.World.AddFact(fact);
        if (told)
            CanonSlotManager.Admit(city, new ReportState(s.World.NextReportIdAndAdvance(), fact.Id, city.Id, TransmissionMediumType.OralTradition, 0, 0.9, now, now),
                s.World.HistoryRules, now);
    }

    private static void Famine(Scene s, City city, bool told) => Happened(s, city, WorldEventKind.Starvation, $"famine|{city.Id.Value}|20|0|0", told);

    private static double Pull(Scene s, City city) => TownTales.Of(s.World)?.Pull(s.House, s.Home.Id, city.Id) ?? 1;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_famine_the_city_tells_pushes_away_and_one_nobody_tells_does_not(bool ownCity)
    {
        var told = New(new());
        Famine(told, ownCity ? told.Home : told.Other, told: true);
        Assert.True(Pull(told, ownCity ? told.Home : told.Other) < 1);
        Assert.Equal(1, Pull(told, ownCity ? told.Other : told.Home)); // a outra não tem culpa

        var hidden = New(new());
        Famine(hidden, ownCity ? hidden.Home : hidden.Other, told: false);
        Assert.Equal(1, Pull(hidden, ownCity ? hidden.Home : hidden.Other));
    }

    [Fact]
    public void Who_knows_nobody_there_does_not_know_the_story_until_a_friend_tells_it()
    {
        var s = New(new(), friends: false);
        Famine(s, s.Home, told: true);
        Assert.Equal(1, Pull(s, s.Home));

        Befriend(s.World, s.Head, s.Neighbour);
        Assert.True(Pull(s, s.Home) < 1);
    }

    [Fact]
    public void Many_famines_told_weigh_as_the_worst_one()
    {
        var (one, three) = (New(new()), New(new()));
        Famine(one, one.Home, told: true);
        for (int i = 0; i < 3; i++) Famine(three, three.Home, told: true);
        Assert.Equal(Pull(one, one.Home), Pull(three, three.Home));
    }

    /// <summary>Quem nada sabe da outra cidade não a supõe melhor: a fome da sua pesa igual nas duas, e a casa não vai e volta.</summary>
    [Fact]
    public void An_unknown_city_is_not_taken_for_a_better_one()
    {
        var s = New(new(), friends: false);
        Befriend(s.World, s.Head, s.Neighbour);
        Famine(s, s.Home, told: true);
        Assert.True(Pull(s, s.Home) < 1);
        Assert.Equal(Pull(s, s.Home), Pull(s, s.Other));

        Befriend(s.World, s.Head, s.Away); // soube que lá não houve fome
        Assert.True(Pull(s, s.Home) < Pull(s, s.Other));
    }

    [Fact]
    public void The_dread_fades_and_the_city_that_was_born_there_and_survived_becomes_a_pride()
    {
        var s = New(new());
        Happened(s, s.Home, WorldEventKind.SettlementFounded, $"{s.Home.Id.Value}||-1|", told: true);
        Assert.Equal(1, Pull(s, s.Home)); // sem crise nenhuma, não há do que se orgulhar
        Famine(s, s.Home, told: true);
        double fresh = Pull(s, s.Home);

        s.World.CurrentDate = s.World.CurrentDate.AddYears(60);

        Assert.True(fresh < 1, $"{fresh}");
        Assert.True(Pull(s, s.Home) > 1, $"{Pull(s, s.Home)}");
    }

    [Theory]
    [InlineData(WorldEventKind.Assault)]
    [InlineData(WorldEventKind.Kidnapped)]
    public void A_crime_the_city_tells_of_someone_from_the_other_city_is_a_grudge_against_it(WorldEventKind crime)
    {
        var s = New(new());
        Happened(s, s.Home, crime, $"{s.Away.Id.Value}|{s.Neighbour.Id.Value}", told: true, s.Away, s.Neighbour);
        Assert.True(Pull(s, s.Other) < 1);
        Assert.Equal(1, Pull(s, s.Home));
        double once = Pull(s, s.Other);
        Happened(s, s.Home, crime, $"{s.Away.Id.Value}|{s.Neighbour.Id.Value}", told: true, s.Away, s.Neighbour);
        Assert.Equal(once, Pull(s, s.Other)); // dez crimes contados não fazem dez rancores

        var own = New(new());
        Happened(own, own.Home, crime, $"{own.Neighbour.Id.Value}|{own.Away.Id.Value}", told: true, own.Neighbour, own.Away);
        Assert.Equal(1, Pull(own, own.Other));
    }

    [Fact]
    public void Without_the_rule_nothing_weighs()
    {
        var s = New(null);
        Famine(s, s.Home, told: true);
        Assert.Null(TownTales.Of(s.World));
    }

    [Theory]
    [InlineData("""{"TownHistory":{}}""", true)]
    [InlineData("""{"TownHistory":{"Memory":null}}""", false)]
    public void The_scenario_turns_it_on_and_off(string json, bool on) => Assert.Equal(on, TownHistoryScenarioBlock.Read(json).Value!.Memory is not null);

    [Fact]
    public void A_wrong_number_is_refused_with_the_path() => Assert.StartsWith("TownHistory.Memory.PrideWeight",
        TownHistoryScenarioBlock.Read("""{"TownHistory":{"Memory":{"PrideWeight":-1}}}""").Error);
}
