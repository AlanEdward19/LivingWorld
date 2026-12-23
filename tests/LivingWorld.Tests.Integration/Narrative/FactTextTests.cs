using LivingWorld.Api.Narrative;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Population.Archive;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Narrative;

/// <summary>#125: a frase de um fato diz o nome de quem o viveu, e de mais ninguém.</summary>
public class FactTextTests
{
    private static readonly string Died = LivingEventPresentationCatalog.Describe(WorldEventKind.Death);

    /// <summary>A planta 1 morreu, e a pessoa 1 está viva: a frase sai sem nome. Quando a pessoa morre de verdade, a frase tem o dela.</summary>
    [Fact]
    public void A_death_that_was_not_of_the_person_is_told_without_a_name()
    {
        var (world, _) = ScenarioRunner.Create(125, initialPopulation: 4);
        var person = world.Npcs[0];
        var fact = new Fact(new FactId(1), world.CurrentDate.TotalHours, WorldEventKind.Death, [person.Id], null, 0.5, $"{person.Id.Value}");
        Assert.EndsWith(": " + Died, FactText.Of(world, fact));

        person.Die(world.CurrentDate);
        Assert.EndsWith($": {Died} ({person.Name})", FactText.Of(world, fact));
    }

    /// <summary>Quem já foi para o arquivo frio continua com nome na crônica.</summary>
    [Fact]
    public void The_archived_dead_keep_their_names_in_the_chronicle()
    {
        var (world, _) = ScenarioRunner.Create(125, initialPopulation: 4);
        var person = world.Npcs[0];
        person.Die(world.CurrentDate);
        world.ColdArchive.RestoreNpcSummaries(new Dictionary<long, ColdTierArchive.NpcSummary> { [person.Id.Value] = ColdTierArchive.NpcSummary.From(person) });
        world.RemoveRelationshipsOf(person.Id);
        world.RemoveNpc(person.Id);

        var fact = new Fact(new FactId(1), world.CurrentDate.TotalHours, WorldEventKind.Death, [person.Id], null, 0.5, $"{person.Id.Value}");
        Assert.EndsWith($": {Died} ({person.Name})", FactText.Of(world, fact));
    }
}
