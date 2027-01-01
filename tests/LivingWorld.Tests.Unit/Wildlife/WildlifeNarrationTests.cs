using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Wildlife;

/// <summary>#167: o que o cliente lê da caça, do couteiro e do celeiro.</summary>
public sealed class WildlifeNarrationTests
{
    [Fact]
    public void Hunting_the_warden_and_the_barn_are_told_with_names_and_numbers()
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 5).World;
        var npc = world.Npcs[0];
        string? Tell(WorldEventKind kind, string payload) => WildlifeEventNarrator.Describe(world, new WorldEvent(1, kind, payload));

        Assert.Equal($"{npc.Name} caçou um coelho: 3 porções de carne", Tell(WorldEventKind.AnimalHunted, $"9|{npc.Id.Value}|rabbit|3"));
        Assert.Equal($"{npc.Name} voltou da caça com ferimentos, perdeu 15 de saúde", Tell(WorldEventKind.HuntingAccident, $"{npc.Id.Value}|15"));
        Assert.Contains("6 meses além", Tell(WorldEventKind.GranarySale, "0|500|100|20|30"));
        Assert.Contains("só até a próxima colheita", Tell(WorldEventKind.GranarySale, "0|0|100|20|30"));
        Assert.Null(Tell(WorldEventKind.Birth, "1|2|3"));
        world.UseWildlife(new LivingWorld.Domain.Ecology.WildlifeRules { Species = [new() { Species = "bicho-x", Title = "uma lebre-do-mato" }] });
        Assert.Equal($"{npc.Name} caçou uma lebre-do-mato: 1 porção de carne", Tell(WorldEventKind.AnimalHunted, $"9|{npc.Id.Value}|bicho-x|1"));
        Assert.Contains("caçar no que é do senhor", CrimeEventNarrator.Describe(world, new WorldEvent(1, WorldEventKind.Banished, $"{npc.Id.Value}|1|caca_proibida|sentenca")));
    }
}
