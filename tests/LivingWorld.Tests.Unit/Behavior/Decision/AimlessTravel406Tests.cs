using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#406: com a companhia crítica, a utilidade que escolhe "viajar" sem motivo (a solidão desconta a conversa, e a base das ações sem
/// necessidade vence) não manda mais a pessoa ir e voltar entre a casa e a cama, o posto ou a banca: ela vai atrás de companhia com destino (a
/// casa do conhecido, AD-186) pelo caminho de sempre.</summary>
public class AimlessTravel406Tests
{
    // sem medo de se arriscar (o traço que puxa Travel), firme (o à toa pesa menos), reservada (a conversa pesa menos), sem gana de trabalho
    private static readonly Personality Restless = Personality.Create(0, 0, 0, 100, 0, 0, 0, 0, 0, 0).Value!;

    private static Npc Person(WorldState world, long id, CellCoord at, Personality personality)
    {
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, at,
            motherId: null, fatherId: null, household: null, health: 100, personality: personality, profession: ProfessionType.None, currentLocation: at, city: city.Id);
        world.AddNpc(npc);
        var home = new Household(new HouseholdId(id), at, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(home);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    [Fact]
    public void A_lonely_person_whom_the_utility_sends_travelling_without_purpose_goes_to_the_friend_instead()
    {
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 0);
        clock.Run(world, 16); // a tarde
        var square = world.ActiveCities().First().Location;
        var lonely = Person(world, 1, new CellCoord(square.X + 6, square.Y), Restless);
        var friend = Person(world, 2, new CellCoord(square.X, square.Y + 6), Restless);
        world.GetOrCreateRelationship(new RelationshipKey(lonely.Id, friend.Id), 1).CopyAxesFrom(Relationship.FromAxes(50, 80, 50, 0, 1));
        lonely.SetSocial(0, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, lonely, world.CurrentDate.TotalHours, default, loneliness: 1.0);
        var why = BehaviorDecisionSystem.ExplainDecision(world, lonely);
        Assert.True(why.Contains("winner=Travel"), why); // a utilidade escolhe a ida sem motivo

        world.ReplaceNpcWake(lonely.Id.Value, world.CurrentDate.TotalHours + 1); // decide na próxima hora
        clock.Run(world, 1);

        // chegou à amiga no mesmo tick (a ida de segundos) ou está a caminho dela com o motivo da conversa; nunca em viagem sem motivo
        Assert.True(lonely.CurrentLocation == friend.CurrentLocation || lonely.CurrentAction == ActionType.Travel && lonely.TravelPurpose == ActionType.Socialize,
            $"{lonely.CurrentAction} ({lonely.TravelPurpose}) em {lonely.CurrentLocation}; a amiga em {friend.CurrentLocation}");
    }

    private static (WorldState World, WorldClock Clock, Npc Lonely, CellCoord Home, CellCoord Square) AwayFromHome()
    {
        var layout = LivingWorld.Domain.Cities.CityLayoutRules.Default with
        {
            Streets = LivingWorld.Domain.Cities.CityLayoutRules.Default.Streets with { AfterWorkOutings = false },
        };
        var (world, clock) = ScenarioRunner.Create(1, initialPopulation: 0, cityLayout: layout);
        clock.Run(world, 16); // a tarde
        var square = world.ActiveCities().First().Location;
        var lonely = Person(world, 1, new CellCoord(square.X + 14, square.Y), Restless); // a casa longe do largo (além de SeekCompanyMaxCells): só a casa atrai
        var home = lonely.CurrentLocation;
        var city = world.ActiveCities().First();
        var spouse = new Npc(new NpcId(2), "p2 Galmor", Sex.Male, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, home,
            motherId: null, fatherId: null, household: null, health: 100, personality: Restless, profession: ProfessionType.None, currentLocation: home, city: city.Id);
        world.AddNpc(spouse);
        var household = world.FindHousehold(lonely.Household!.Value)!;
        household.AddMember(spouse.Id);
        spouse.JoinHousehold(household.Id);
        lonely.MoveTo(new CellCoord(square.X + 14, square.Y + 6), world.CurrentDate.TotalHours); // longe de casa, sem ninguém por perto
        lonely.SetSocial(0, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, lonely, world.CurrentDate.TotalHours, default, loneliness: 1.0);
        return (world, clock, lonely, home, square);
    }

    /// <summary>#426: longe de casa, de folga e sem ninguém ao alcance, quem está só não conversa sozinho no meio da rua: volta para casa, onde a
    /// família está, com o motivo da conversa (antes de #406 a ida sem motivo o levava; com #406 sem isto ele ficava). Sem o passeio do tempo livre
    /// (#242 desligado), que já leva para casa quem está à toa à tarde: só a ida atrás de companhia (AD-186) pode tirá-lo de onde está.</summary>
    [Fact]
    public void A_lonely_person_away_from_home_goes_home_to_the_family_to_talk()
    {
        var (world, clock, lonely, home, square) = AwayFromHome();
        world.ReplaceNpcWake(lonely.Id.Value, world.CurrentDate.TotalHours + 1);
        clock.Run(world, 1);

        // a casa com a família (ou a caminho dela, com o motivo da conversa); sem #426 conversava sozinho onde estava
        Assert.True(lonely.CurrentLocation == home && lonely.CurrentAction == ActionType.Socialize || lonely.CurrentAction == ActionType.Travel && lonely.TravelPurpose == ActionType.Socialize,
            $"{lonely.CurrentAction} ({lonely.TravelPurpose}) em {lonely.CurrentLocation}; a casa em {home}, o largo em {square}");
    }

    /// <summary>#690: a mãe e a linha dela têm a mesma pessoa na mesma hora, e a mesma thread pode viver as duas: a folga achada numa não vale na outra.</summary>
    [Fact]
    public void Being_off_duty_in_one_world_says_nothing_about_the_same_person_in_another()
    {
        var mother = AwayFromHome();
        var line = AwayFromHome();
        Assert.Equal(mother.Lonely.Id, line.Lonely.Id);
        long now = mother.World.CurrentDate.TotalHours;
        // o que a decisão da mãe deixa na thread (a chegada em casa, no mesmo tick, já o apagaria: por isso é posto à mão)
        typeof(BehaviorDecisionSystem).GetField("_offDutyAway", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .SetValue(null, ((WorldState?)mother.World, mother.Lonely.Id.Value, mother.World.CurrentDate.TotalMilliseconds));
        Assert.Equal(BehaviorDecisionSystem.SeekGate.Open, Gate(mother.World, mother.Lonely));
        Assert.Equal(BehaviorDecisionSystem.SeekGate.Away, Gate(line.World, line.Lonely));

        BehaviorDecisionSystem.SeekGate Gate(WorldState world, Npc npc) =>
            BehaviorDecisionSystem.WhyNotSeeking(world, npc, world.FindHousehold(npc.Household!.Value)!, now);
    }
}
