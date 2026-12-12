using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>AD-186: quem quer conversar e está só em casa sai para achar alguém (o conhecido de quem mais gosta, senão o largo);
/// com alguém perto, ou com a regra desligada, conversa onde está.</summary>
public class SeekCompanyTests
{
    private static readonly Personality Neutral = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private static WorldState World(bool seek = true, bool sight = true)
    {
        var needs = ScenarioRunner.DefaultNeedsRules with { Psyche = ScenarioRunner.DefaultNeedsRules.Psyche with { SeekCompany = seek } };
        // #398: sem a saída pelo que se sabe (StreetRules.SightOuting), a ida lê a verdade do largo, como a AD-186 nasceu
        var layout = sight ? null : LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = LivingWorld.Domain.Cities.CityLayoutRules.Default.Streets with { SightOuting = null } };
        return ScenarioRunner.Create(1, initialPopulation: 0, needsRules: needs, cityLayout: layout).World;
    }

    private static Npc Person(WorldState world, long id, CellCoord at)
    {
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, at,
            motherId: null, fatherId: null, household: null, health: 100, personality: Neutral, profession: ProfessionType.None, currentLocation: at, city: city.Id);
        world.AddNpc(npc);
        var home = new Household(new HouseholdId(id), at, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(home);
        npc.JoinHousehold(home.Id);
        npc.SetSocial(0, world.CurrentDate.TotalHours); // sente falta de gente
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, npc, world.CurrentDate.TotalHours, default, loneliness: 0.5); // e já se sente só
        return npc;
    }

    private static void Likes(WorldState world, Npc who, Npc whom, double affection) =>
        world.GetOrCreateRelationship(new RelationshipKey(who.Id, whom.Id), 1).CopyAxesFrom(Relationship.FromAxes(50, affection, 50, 0, 1));

    [Fact]
    public void Alone_at_home_she_goes_to_the_friend_she_likes_most_and_with_company_she_stays()
    {
        var world = World();
        var city = world.ActiveCities().First().Location;
        var lonely = Person(world, 1, new CellCoord(city.X + 6, city.Y));
        var friend = Person(world, 2, new CellCoord(city.X - 6, city.Y));
        var acquaintance = Person(world, 3, new CellCoord(city.X, city.Y + 6));
        Likes(world, lonely, friend, 80);
        Likes(world, lonely, acquaintance, 20);

        Assert.Equal(friend.CurrentLocation, BehaviorDecisionSystem.CompanyDestinationOf(world, lonely));

        // outro mundo (a resposta fica guardada no tick): com alguém ao lado, conversa ali mesmo
        var other = World();
        var c2 = other.ActiveCities().First().Location;
        var withCompany = Person(other, 1, new CellCoord(c2.X + 6, c2.Y));
        var neighbour = Person(other, 2, new CellCoord(c2.X + 7, c2.Y));
        var far = Person(other, 3, new CellCoord(c2.X - 6, c2.Y));
        Likes(other, withCompany, far, 80);
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(other, withCompany));
    }

    [Fact]
    public void Who_does_not_miss_company_or_is_away_from_home_does_not_go_looking()
    {
        var world = World();
        var city = world.ActiveCities().First().Location;
        var content = Person(world, 1, new CellCoord(city.X + 6, city.Y));
        content.SetSocial(100, world.CurrentDate.TotalHours);
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(world, content));

        var away = Person(world, 2, new CellCoord(city.X - 6, city.Y));
        away.MoveTo(new CellCoord(city.X - 6, city.Y + 4), 1);
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(world, away));
    }

    [Fact]
    public void Knowing_no_one_she_goes_to_the_square_when_people_are_there_and_without_the_rule_she_talks_alone()
    {
        var world = World(sight: false);
        var city = world.ActiveCities().First().Location;
        var lonely = Person(world, 1, new CellCoord(city.X + 6, city.Y));
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(world, lonely)); // pela verdade (sem #398), a praça vazia não chama ninguém
        var habit = World();
        var habitCity = habit.ActiveCities().First().Location;
        Assert.Equal(habitCity, BehaviorDecisionSystem.CompanyDestinationOf(habit, Person(habit, 1, new CellCoord(habitCity.X + 6, habitCity.Y)))); // #398: de casa ela não vê o largo; vai pelo costume
        var busy = World();
        var busyCity = busy.ActiveCities().First().Location;
        var lonelyToo = Person(busy, 1, new CellCoord(busyCity.X + 6, busyCity.Y));
        Person(busy, 2, busyCity); // alguém no largo
        Assert.Equal(busyCity, BehaviorDecisionSystem.CompanyDestinationOf(busy, lonelyToo));

        var off = World(seek: false);
        var offCity = off.ActiveCities().First().Location;
        var alone = Person(off, 1, new CellCoord(offCity.X + 6, offCity.Y));
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(off, alone));
    }
}
