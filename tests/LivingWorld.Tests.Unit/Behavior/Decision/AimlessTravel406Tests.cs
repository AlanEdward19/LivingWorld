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
}
